using ExpenseTracker.Application.Accounts;
using ExpenseTracker.Application.Categories;
using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Ledger;
using ExpenseTracker.Application.Transactions;
using ExpenseTracker.Domain.Accounts;
using ExpenseTracker.Domain.Categories;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Transactions;

namespace ExpenseTracker.Testing;

internal sealed class UnavailableNormalizationAccess : ITransactionNormalizationAccess
{
    public Task<TransactionNormalizationSnapshot> NormalizeAsync(UserIdentity owner, Guid transactionId, Guid operationId, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("Normalization is intentionally unavailable in this ledger-only fixture.");
    public Task<TransactionNormalizationView?> GetCurrentAsync(UserIdentity owner, Guid transactionId, CancellationToken cancellationToken) =>
        Task.FromResult<TransactionNormalizationView?>(null);
    public Task<TransactionNormalizationSnapshot?> NormalizeVersionAsync(UserIdentity owner, Guid transactionId,
        long expectedVersion, Guid operationId, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("Normalization is intentionally unavailable in this ledger-only fixture.");
}

internal sealed class InMemoryLedgerWriteCoordinator : ILedgerWriteCoordinator
{
    private readonly SemaphoreSlim gate = new(1, 1);
    public async Task<T> ExecuteAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);
        try { return await operation(cancellationToken); }
        finally { gate.Release(); }
    }
}

internal sealed class InMemoryTransactionRepository(IFinancialAccountRepository accounts, ICategoryRepository categories) : ITransactionRepository
{
    private readonly Dictionary<Guid, FinancialTransaction> transactions = [];
    private readonly Dictionary<(string Issuer, string Subject, Guid OperationId), TransactionCreateReceipt> receipts = [];
    private readonly object gate = new();
    public Task<TransactionCreateReceipt?> FindCreateReceiptAsync(UserIdentity owner, Guid operationId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate) return Task.FromResult(receipts.GetValueOrDefault((owner.Issuer, owner.Subject, operationId)));
    }
    public Task SaveCreateReceiptAsync(UserIdentity owner, Guid operationId, TransactionCreateReceipt receipt, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (receipt.Transaction.OwnerKey != Key(owner)) throw new InvalidOperationException("Owner mismatch.");
        lock (gate) receipts.Add((owner.Issuer, owner.Subject, operationId), receipt);
        return Task.CompletedTask;
    }
    public Task<IReadOnlyList<AccountTransactionTotals>> TotalsAsync(UserIdentity owner, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate) return Task.FromResult<IReadOnlyList<AccountTransactionTotals>>(transactions.Values.Where(t => t.OwnerKey == Key(owner) && !t.IsDeleted)
            .GroupBy(t => new { t.AccountId, t.Currency }).Select(g => new AccountTransactionTotals(g.Key.AccountId, g.Key.Currency.Value,
                ExactDecimal.Sum(g.Where(t => t.TransactionType == "income").Select(t => t.Amount.Value)).ToString(),
                ExactDecimal.Sum(g.Where(t => t.TransactionType == "expense").Select(t => t.Amount.Value)).ToString())).ToArray());
    }
    public Task<FinancialTransaction?> FindAsync(UserIdentity owner, Guid id, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate) return Task.FromResult(transactions.TryGetValue(id, out var t) && t.OwnerKey == Key(owner) && !t.IsDeleted ? t : null);
    }
    public Task<IReadOnlyList<FinancialTransaction>> ListAsync(UserIdentity owner, TransactionFilter filter, TransactionCursor? cursor, int limit, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate) return Task.FromResult<IReadOnlyList<FinancialTransaction>>(transactions.Values.Where(t => t.OwnerKey == Key(owner) && !t.IsDeleted &&
            (filter.AccountId is null || t.AccountId == filter.AccountId) && (filter.CategoryId is null || t.CategoryId == filter.CategoryId) &&
            (filter.TransactionType is null || t.TransactionType == filter.TransactionType) && (filter.Currency is null || t.Currency.Value == filter.Currency) &&
            (filter.From is null || t.OccurredOn >= filter.From) && (filter.To is null || t.OccurredOn <= filter.To) &&
            (filter.NormalizedMerchant is null || t.NormalizedMerchant == filter.NormalizedMerchant) &&
            (TransactionText.Normalize(filter.Query) is not { } query || t.NormalizedMerchant?.Contains(query, StringComparison.Ordinal) == true || TransactionText.Normalize(t.Note)?.Contains(query, StringComparison.Ordinal) == true) &&
            (cursor is null || cursor.IsAfter(t.OccurredOn, t.Id))).OrderByDescending(t => t.OccurredOn).ThenByDescending(t => t.Id.ToString("D"), StringComparer.Ordinal).Take(limit).ToArray());
    }
    public Task<bool> IsReferencedAsync(UserIdentity owner, Guid categoryId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate) return Task.FromResult(transactions.Values.Any(t => t.OwnerKey == Key(owner) && t.CategoryId == categoryId));
    }
    public async Task CreateAsync(UserIdentity owner, FinancialTransaction transaction, CancellationToken cancellationToken)
    {
        await Validate(owner, transaction, cancellationToken);
        lock (gate) transactions.Add(transaction.Id, transaction);
    }
    public async Task<bool> TryUpdateAsync(UserIdentity owner, FinancialTransaction transaction, long expectedVersion,
        bool allowArchivedAccount, bool allowArchivedCategory, CancellationToken cancellationToken)
    {
        if (transaction.OwnerKey != Key(owner)) throw new InvalidOperationException("Owner mismatch.");
        if (!transaction.IsDeleted)
            await Validate(owner, transaction, cancellationToken, allowArchivedAccount, allowArchivedCategory);
        lock (gate)
        {
            if (!transactions.TryGetValue(transaction.Id, out var current) || current.OwnerKey != Key(owner) || current.IsDeleted || current.Version != expectedVersion) return false;
            transactions[transaction.Id] = transaction; return true;
        }
    }
    private async Task Validate(UserIdentity owner, FinancialTransaction transaction, CancellationToken ct,
        bool allowArchivedAccount = false, bool allowArchivedCategory = false)
    {
        if (transaction.OwnerKey != Key(owner)) throw new InvalidOperationException("Owner mismatch.");
        var account = await accounts.FindAsync(owner, transaction.AccountId, ct) ?? throw new LedgerNotFoundException();
        var category = await categories.FindAsync(owner, transaction.CategoryId, ct) ?? throw new LedgerNotFoundException();
        if (account.IsArchived && !allowArchivedAccount)
            throw new DomainValidationException("accountId", "An active owned account is required.");
        if (category.IsArchived && !allowArchivedCategory)
            throw new DomainValidationException("categoryId", "An active category of the selected transaction type is required.");
        if (account.Currency != transaction.Currency) throw new DomainValidationException("currency", "Currency must match the selected account.");
        if (category.Type != transaction.TransactionType)
            throw new DomainValidationException("categoryId", "An active category of the selected transaction type is required.");
    }
    private static OwnerKey Key(UserIdentity owner) => OwnerKey.Create(owner.Issuer, owner.Subject);
}

internal sealed class InMemoryFinancialAccountRepository : IFinancialAccountRepository
{
    private readonly Dictionary<Guid, FinancialAccount> accounts = [];
    private readonly object gate = new();

    public Task<IReadOnlyList<FinancialAccount>> ListAsync(UserIdentity owner, bool includeArchived, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate) return Task.FromResult<IReadOnlyList<FinancialAccount>>(accounts.Values
            .Where(a => a.OwnerKey == Key(owner) && (includeArchived || !a.IsArchived)).OrderBy(a => a.NormalizedName).ToArray());
    }

    public Task<FinancialAccount?> FindAsync(UserIdentity owner, Guid id, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate) return Task.FromResult(accounts.TryGetValue(id, out var a) && a.OwnerKey == Key(owner) ? a : null);
    }

    public Task CreateAsync(UserIdentity owner, FinancialAccount account, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (account.OwnerKey != Key(owner)) throw new InvalidOperationException("Owner mismatch.");
        lock (gate)
        {
            CheckDuplicate(account);
            accounts.Add(account.Id, account);
        }
        return Task.CompletedTask;
    }

    public Task<bool> TryUpdateAsync(UserIdentity owner, FinancialAccount account, long expectedVersion, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (account.OwnerKey != Key(owner)) throw new InvalidOperationException("Owner mismatch.");
        lock (gate)
        {
            if (!accounts.TryGetValue(account.Id, out var current) || current.OwnerKey != Key(owner) || current.Version != expectedVersion)
                return Task.FromResult(false);
            CheckDuplicate(account);
            accounts[account.Id] = account;
            return Task.FromResult(true);
        }
    }

    private void CheckDuplicate(FinancialAccount account)
    {
        if (!account.IsArchived && accounts.Values.Any(a => a.Id != account.Id && a.OwnerKey == account.OwnerKey &&
            !a.IsArchived && a.NormalizedName == account.NormalizedName)) throw new LedgerConflictException("An active account with this name already exists.");
    }

    private static OwnerKey Key(UserIdentity owner) => OwnerKey.Create(owner.Issuer, owner.Subject);
}

internal sealed class InMemoryCategoryRepository : ICategoryRepository
{
    private readonly Dictionary<Guid, Category> categories = SystemCategories.All.ToDictionary(c => c.Id);
    private readonly object gate = new();

    public Task<IReadOnlyList<Category>> ListAsync(UserIdentity owner, string? type, bool includeArchived, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate) return Task.FromResult<IReadOnlyList<Category>>(categories.Values.Where(c =>
            (c.IsSystem || c.OwnerKey == Key(owner)) && (type is null || c.Type == type) && (includeArchived || !c.IsArchived))
            .OrderBy(c => c.Type).ThenBy(c => c.NormalizedName).ThenBy(c => c.Id).ToArray());
    }

    public Task<Category?> FindAsync(UserIdentity owner, Guid id, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate) return Task.FromResult(categories.TryGetValue(id, out var c) && (c.IsSystem || c.OwnerKey == Key(owner)) ? c : null);
    }

    public Task CreateAsync(UserIdentity owner, Category category, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (category.OwnerKey != Key(owner)) throw new InvalidOperationException("Owner mismatch.");
        lock (gate)
        {
            CheckDuplicate(category);
            categories.Add(category.Id, category);
        }
        return Task.CompletedTask;
    }

    public Task<bool> TryUpdateAsync(UserIdentity owner, Category category, long expectedVersion, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (category.OwnerKey != Key(owner)) throw new InvalidOperationException("Owner mismatch.");
        lock (gate)
        {
            if (!categories.TryGetValue(category.Id, out var current) || current.OwnerKey != Key(owner) || current.Version != expectedVersion)
                return Task.FromResult(false);
            CheckDuplicate(category);
            categories[category.Id] = category;
            return Task.FromResult(true);
        }
    }

    private void CheckDuplicate(Category category)
    {
        if (!category.IsArchived && categories.Values.Any(c => c.Id != category.Id && c.OwnerKey == category.OwnerKey &&
            c.Type == category.Type && !c.IsArchived && c.NormalizedName == category.NormalizedName))
            throw new LedgerConflictException("An active category with this name and type already exists.");
    }

    private static OwnerKey Key(UserIdentity owner) => OwnerKey.Create(owner.Issuer, owner.Subject);
}

internal sealed class InMemoryTransactionNormalizationRepository(ITransactionRepository transactions) : ITransactionNormalizationRepository
{
    public List<TransactionNormalizationSnapshot> Items { get; } = [];
    public Dictionary<(UserIdentity Owner, Guid Operation), NormalizationOperation> Operations { get; } = [];
    private readonly Dictionary<(UserIdentity Owner, Guid Operation, string Token), NormalizationContinuation> continuations = [];
    public Func<Task>? AfterAppend { get; set; }
    public Func<TransactionNormalizationSnapshot, Task>? BeforeAppend { get; set; }
    public async Task<TransactionNormalizationSnapshot?> AppendIfCurrentAsync(UserIdentity owner, TransactionNormalizationSnapshot snapshot, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (BeforeAppend is not null) await BeforeAppend(snapshot);
        if (snapshot.OwnerKey != OwnerKey.Create(owner.Issuer, owner.Subject)) throw new InvalidOperationException();
        if ((await transactions.FindAsync(owner, snapshot.TransactionId, ct))?.Version != snapshot.TransactionVersion) return null;
        var replay = await FindReplayAsync(owner, snapshot.OperationId, snapshot.TransactionId, snapshot.TransactionVersion, snapshot.TargetCurrency, ct);
        if (replay is not null) return replay;
        Items.Add(snapshot);
        if (AfterAppend is not null) await AfterAppend();
        return (await transactions.FindAsync(owner, snapshot.TransactionId, ct))?.Version == snapshot.TransactionVersion ? snapshot : null;
    }
    public Task<TransactionNormalizationSnapshot?> FindReplayAsync(UserIdentity owner, Guid operation, Guid id, long version, string target, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(Items.SingleOrDefault(x => x.OwnerKey == OwnerKey.Create(owner.Issuer, owner.Subject) && x.OperationId == operation && x.TransactionId == id && x.TransactionVersion == version && x.TargetCurrency == target));
    }
    public async Task<TransactionNormalizationSnapshot?> FindCurrentAsync(UserIdentity owner, Guid id, long version, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var result = Items.LastOrDefault(x => x.OwnerKey == OwnerKey.Create(owner.Issuer, owner.Subject) && x.TransactionId == id && x.TransactionVersion == version);
        return (await transactions.FindAsync(owner, id, ct))?.Version == version ? result : null;
    }
    public Task<NormalizationOperation?> FindOperationAsync(UserIdentity owner, Guid operation, CancellationToken ct)
    { ct.ThrowIfCancellationRequested(); return Task.FromResult(Operations.GetValueOrDefault((owner, operation))); }
    public Task<NormalizationOperation> GetOrCreateOperationAsync(UserIdentity owner, NormalizationOperation candidate, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested(); var key = (owner, candidate.OperationId);
        if (!Operations.TryGetValue(key, out var found)) Operations[key] = found = candidate;
        return Task.FromResult(found);
    }
    public Task<NormalizationContinuation?> FindContinuationAsync(UserIdentity owner, Guid operation, string token, CancellationToken ct)
    { ct.ThrowIfCancellationRequested(); return Task.FromResult(continuations.GetValueOrDefault((owner, operation, token))); }
    public Task<NormalizationContinuation> GetOrCreateContinuationAsync(UserIdentity owner, Guid operation, TransactionCursor position, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var found = continuations.Where(x => x.Key.Owner == owner && x.Key.Operation == operation).Select(x => x.Value).FirstOrDefault(x => x.Position == position);
        if (found is null) { found = new(Guid.NewGuid().ToString("N"), position); continuations.Add((owner, operation, found.Token), found); }
        return Task.FromResult(found);
    }
}
