using System.Globalization;
using System.Text.RegularExpressions;
using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Ledger;
using ExpenseTracker.Application.Transactions;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Transactions;
using MongoDB.Driver;
using MongoDB.Bson;

namespace ExpenseTracker.Infrastructure.Persistence.Ledger;

public sealed class MongoTransactionRepository(IMongoDatabase database, LedgerIndexes indexes, MongoLedgerSession session) : ITransactionRepository
{
    private readonly IMongoCollection<TransactionDocument> transactions = database.GetCollection<TransactionDocument>("transactions");
    private readonly IMongoCollection<TransactionCreateReceiptDocument> receipts = database.GetCollection<TransactionCreateReceiptDocument>("transactionCreateReceipts");

    public async Task<TransactionCreateReceipt?> FindCreateReceiptAsync(UserIdentity owner, Guid operationId, CancellationToken cancellationToken)
    {
        await indexes.EnsureAsync(cancellationToken);
        var filter = ReceiptFilter(owner, operationId);
        // Outside a write transaction use primary/majority committed data for reconciliation.
        var collection = session.Current is null ? receipts.WithReadPreference(ReadPreference.Primary).WithReadConcern(ReadConcern.Majority) : receipts;
        var document = await collection.FindLedger(session, filter).FirstOrDefaultAsync(cancellationToken);
        return document is null ? null : new(document.Fingerprint, document.Transaction.ToDomain());
    }

    public Task SaveCreateReceiptAsync(UserIdentity owner, Guid operationId, TransactionCreateReceipt receipt, CancellationToken cancellationToken)
    {
        EnsureOwner(owner, receipt.Transaction);
        // Do not swallow duplicate-key here: it aborts the whole transaction, including the
        // newly inserted ledger item. The service reconciles only after the coordinator exits.
        return receipts.InsertOneAsync(session.Require(), new TransactionCreateReceiptDocument
        {
            Owner = LedgerOwnerDocument.FromIdentity(owner),
            OperationId = operationId.ToString("D"),
            Fingerprint = receipt.Fingerprint,
            Transaction = TransactionDocument.FromDomain(receipt.Transaction)
        }, cancellationToken: cancellationToken);
    }

    internal static FilterDefinition<TransactionCreateReceiptDocument> ReceiptFilter(UserIdentity owner, Guid operationId) =>
        Builders<TransactionCreateReceiptDocument>.Filter.Eq("owner.issuer", owner.Issuer) &
        Builders<TransactionCreateReceiptDocument>.Filter.Eq("owner.subject", owner.Subject) &
        Builders<TransactionCreateReceiptDocument>.Filter.Eq(r => r.OperationId, operationId.ToString("D"));

    public async Task<IReadOnlyList<AccountTransactionTotals>> TotalsAsync(UserIdentity owner, CancellationToken cancellationToken)
    {
        await indexes.EnsureAsync(cancellationToken);
        var projection = Builders<TransactionDocument>.Projection.Expression(transaction => new TransactionTotalDocument(
            transaction.AccountId, transaction.Currency, transaction.TransactionType, transaction.Amount));
        using var cursor = await transactions.FindLedger(session, LiveFilter(owner)).Project(projection)
            .ToCursorAsync(cancellationToken);
        var totals = new Dictionary<(Guid AccountId, string Currency), (ExactDecimal Income, ExactDecimal Expense)>();
        while (await cursor.MoveNextAsync(cancellationToken))
        {
            foreach (var transaction in cursor.Current)
            {
                var key = (Guid.Parse(transaction.AccountId), transaction.Currency);
                var current = totals.GetValueOrDefault(key, (Income: ExactDecimal.Zero, Expense: ExactDecimal.Zero));
                var amount = ExactDecimal.FromDecimal(transaction.Amount);
                totals[key] = transaction.TransactionType == "income"
                    ? (current.Income + amount, current.Expense)
                    : (current.Income, current.Expense + amount);
            }
        }
        return totals.Select(total => new AccountTransactionTotals(total.Key.AccountId, total.Key.Currency,
            total.Value.Income.ToString(), total.Value.Expense.ToString())).ToArray();
    }

    private sealed record TransactionTotalDocument(string AccountId, string Currency, string TransactionType, decimal Amount);

    public async Task<FinancialTransaction?> FindAsync(UserIdentity owner, Guid id, CancellationToken cancellationToken)
    {
        await indexes.EnsureAsync(cancellationToken);
        var document = await transactions.FindLedger(session, LiveFilter(owner) & Builders<TransactionDocument>.Filter.Eq(t => t.Id, id.ToString("D")))
            .FirstOrDefaultAsync(cancellationToken);
        return document?.ToDomain();
    }

    public async Task<IReadOnlyList<FinancialTransaction>> ListAsync(UserIdentity owner, TransactionFilter filter, TransactionCursor? cursor, int limit, CancellationToken cancellationToken)
    {
        if (limit is < 1 or > 101) throw new DomainValidationException("limit", "The page size is invalid.");
        await indexes.EnsureAsync(cancellationToken);
        var documents = await transactions.FindLedger(session, ListFilter(owner, filter, cursor))
            .SortByDescending(t => t.OccurredOn).ThenByDescending(t => t.Id).Limit(limit).ToListAsync(cancellationToken);
        return documents.Select(t => t.ToDomain()).ToArray();
    }

    public async Task<bool> IsReferencedAsync(UserIdentity owner, Guid categoryId, CancellationToken cancellationToken)
    {
        await indexes.EnsureAsync(cancellationToken);
        // Deleted history intentionally participates in category type immutability.
        return await transactions.FindLedger(session, OwnerFilter(owner) & Builders<TransactionDocument>.Filter.Eq(t => t.CategoryId, categoryId.ToString("D")))
            .AnyAsync(cancellationToken);
    }

    public async Task CreateAsync(UserIdentity owner, FinancialTransaction transaction, CancellationToken cancellationToken)
    {
        EnsureOwner(owner, transaction);
        await RevalidateReferences(owner, transaction, cancellationToken);
        try { await transactions.InsertOneAsync(session.Require(), TransactionDocument.FromDomain(transaction), cancellationToken: cancellationToken); }
        catch (MongoWriteException error) when (error.WriteError.Category == ServerErrorCategory.DuplicateKey)
        { throw new LedgerConflictException("The transaction already exists."); }
    }

    public async Task<bool> TryUpdateAsync(UserIdentity owner, FinancialTransaction transaction, long expectedVersion,
        bool allowArchivedAccount, bool allowArchivedCategory, CancellationToken cancellationToken)
    {
        EnsureOwner(owner, transaction);
        if (expectedVersion < 1 || transaction.Version != checked(expectedVersion + 1))
            throw new InvalidOperationException("Transaction version must advance exactly once.");
        if (!transaction.IsDeleted)
            await RevalidateReferences(owner, transaction, cancellationToken, allowArchivedAccount, allowArchivedCategory);
        var result = await transactions.ReplaceOneAsync(session.Require(), UpdateFilter(owner, transaction.Id, expectedVersion),
            TransactionDocument.FromDomain(transaction), new ReplaceOptions { Collation = Collation.Simple }, cancellationToken);
        return result.MatchedCount == 1;
    }

    private async Task RevalidateReferences(UserIdentity owner, FinancialTransaction transaction, CancellationToken ct,
        bool allowArchivedAccount = false, bool allowArchivedCategory = false)
    {
        var accounts = database.GetCollection<FinancialAccountDocument>("financialAccounts");
        var categories = database.GetCollection<CategoryDocument>("categories");
        var accountFilter = MongoFinancialAccountRepository.OwnerFilter(owner) & Builders<FinancialAccountDocument>.Filter.Eq(a => a.Id, transaction.AccountId.ToString("D"));
        var categoryFilter = MongoCategoryRepository.VisibleFilter(owner) & Builders<CategoryDocument>.Filter.Eq(c => c.Id, transaction.CategoryId.ToString("D"));
        var account = await accounts.FindLedger(session, accountFilter).FirstOrDefaultAsync(ct) ?? throw new LedgerNotFoundException();
        var category = await categories.FindLedger(session, categoryFilter).FirstOrDefaultAsync(ct) ?? throw new LedgerNotFoundException();
        if (account.Status != "active" && !allowArchivedAccount)
            throw new DomainValidationException("accountId", "An active owned account is required.");
        if (account.Currency != transaction.Currency.Value) throw new DomainValidationException("currency", "Currency must match the selected account.");
        if ((category.Status != "active" && !allowArchivedCategory) || category.TransactionType != transaction.TransactionType)
            throw new DomainValidationException("categoryId", "An active category of the selected transaction type is required.");
        // Snapshot reads alone permit write skew. Real writes conflict with concurrent archive/type edits,
        // causing the driver's transaction retry to re-read the winning reference state.
        if (account.Status == "active")
            await accounts.UpdateOneAsync(session.Require(), accountFilter, Builders<FinancialAccountDocument>.Update.Inc(a => a.ReferenceRevision, 1),
                new UpdateOptions { Collation = Collation.Simple }, ct);
        // System categories are immutable shared references. Writing their global
        // document would create cross-owner contention without guarding any race.
        if (category.Owner is not null && category.Status == "active")
            await categories.UpdateOneAsync(session.Require(), categoryFilter, Builders<CategoryDocument>.Update.Inc(c => c.ReferenceRevision, 1),
                new UpdateOptions { Collation = Collation.Simple }, ct);
    }

    internal static FilterDefinition<TransactionDocument> OwnerFilter(UserIdentity owner) =>
        Builders<TransactionDocument>.Filter.Eq("owner.issuer", owner.Issuer) & Builders<TransactionDocument>.Filter.Eq("owner.subject", owner.Subject);
    private static FilterDefinition<TransactionDocument> LiveFilter(UserIdentity owner) =>
        OwnerFilter(owner) & Builders<TransactionDocument>.Filter.Eq(t => t.IsDeleted, false);
    internal static FilterDefinition<TransactionDocument> UpdateFilter(UserIdentity owner, Guid id, long version) =>
        LiveFilter(owner) & Builders<TransactionDocument>.Filter.Eq(t => t.Id, id.ToString("D")) & Builders<TransactionDocument>.Filter.Eq(t => t.Version, version);

    internal static FilterDefinition<TransactionDocument> ListFilter(UserIdentity owner, TransactionFilter filter, TransactionCursor? cursor)
    {
        var f = Builders<TransactionDocument>.Filter;
        var result = LiveFilter(owner);
        if (filter.AccountId is { } account) result &= f.Eq(t => t.AccountId, account.ToString("D"));
        if (filter.CategoryId is { } category) result &= f.Eq(t => t.CategoryId, category.ToString("D"));
        if (filter.TransactionType is { } type) result &= f.Eq(t => t.TransactionType, type);
        if (filter.Currency is { } currency) result &= f.Eq(t => t.Currency, currency);
        if (filter.From is { } from) result &= f.Gte(t => t.OccurredOn, from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        if (filter.To is { } to) result &= f.Lte(t => t.OccurredOn, to.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        if (filter.NormalizedMerchant is { } merchant) result &= f.Eq(t => t.NormalizedMerchant, merchant);
        if (TransactionText.Normalize(filter.Query) is { } query)
        {
            var literal = new BsonRegularExpression(Regex.Escape(query));
            // Older records have no normalized note. Keep their notes searchable without
            // interpreting user input as regex or converting notes into merchant history.
            var legacy = new BsonRegularExpression(string.Join(@"\s+", query.Split(' ').Select(Regex.Escape)), "i");
            result &= f.Regex(t => t.NormalizedMerchant, literal) | f.Regex(t => t.NormalizedNote, literal)
                | (f.Eq(t => t.NormalizedNote, null) & f.Regex(t => t.Note, legacy));
        }
        if (cursor is not null)
        {
            var date = cursor.OccurredOn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            result &= f.Lt(t => t.OccurredOn, date) | (f.Eq(t => t.OccurredOn, date) & f.Lt(t => t.Id, cursor.Id.ToString("D")));
        }
        return result;
    }

    private static void EnsureOwner(UserIdentity owner, FinancialTransaction transaction)
    {
        if (transaction.OwnerKey != OwnerKey.Create(owner.Issuer, owner.Subject)) throw new InvalidOperationException("Transaction owner mismatch.");
    }
}
