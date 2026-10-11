using ExpenseTracker.Application.Accounts;
using ExpenseTracker.Application.Categories;
using ExpenseTracker.Application.Identity;
using ExpenseTracker.Domain.Accounts;
using ExpenseTracker.Domain.Categories;
using ExpenseTracker.Domain.Common;

namespace ExpenseTracker.Testing;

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
