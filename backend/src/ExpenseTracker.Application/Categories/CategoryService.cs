using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Ledger;
using ExpenseTracker.Domain.Categories;
using ExpenseTracker.Domain.Common;

namespace ExpenseTracker.Application.Categories;

public sealed record CreateCategoryCommand(string Name, string TransactionType, string? Icon = null, string? ColorToken = null);
public sealed record UpdateCategoryCommand(string Name, string TransactionType, long Version, string? Icon = null, string? ColorToken = null);

public sealed class CategoryService(ICategoryRepository repository, ICategoryUsage usage, TimeProvider timeProvider, ILedgerWriteCoordinator writes)
{
    public Task<IReadOnlyList<Category>> ListAsync(UserIdentity owner, string? type, bool includeArchived, CancellationToken cancellationToken)
    {
        if (type is not null) Category.ValidateType(type);
        return repository.ListAsync(owner, type, includeArchived, cancellationToken);
    }

    public async Task<Category> GetAsync(UserIdentity owner, Guid id, CancellationToken cancellationToken) =>
        await repository.FindAsync(owner, id, cancellationToken) ?? throw new LedgerNotFoundException();

    public Task<Category> CreateAsync(UserIdentity owner, CreateCategoryCommand command, CancellationToken cancellationToken) =>
        writes.ExecuteAsync(async cancellationToken =>
    {
        var category = Category.Create(OwnerKey.Create(owner.Issuer, owner.Subject), command.Name,
            command.TransactionType, timeProvider.GetUtcNow(), command.Icon, command.ColorToken);
        await repository.CreateAsync(owner, category, cancellationToken);
        return category;
    }, cancellationToken);

    public Task<Category> UpdateAsync(UserIdentity owner, Guid id, UpdateCategoryCommand command, CancellationToken cancellationToken) =>
        writes.ExecuteAsync(async cancellationToken =>
    {
        var current = await GetAsync(owner, id, cancellationToken);
        // Check locally before querying usage or producing any persistence side effect.
        var now = timeProvider.GetUtcNow();
        var updated = current.Update(command.Name, command.TransactionType, command.Version, now,
            icon: command.Icon, colorToken: command.ColorToken);
        if (current.Type != updated.Type && await usage.IsReferencedAsync(owner, id, cancellationToken))
            throw new LedgerConflictException("A referenced category cannot change type.");
        if (!await repository.TryUpdateAsync(owner, updated, command.Version, cancellationToken))
            throw new LedgerConflictException("The category changed. Reload and retry with its current version.");
        return updated;
    }, cancellationToken);

    public Task<Category> ArchiveAsync(UserIdentity owner, Guid id, long version, CancellationToken cancellationToken) =>
        writes.ExecuteAsync(async cancellationToken =>
    {
        var current = await GetAsync(owner, id, cancellationToken);
        var updated = current.Archive(version, timeProvider.GetUtcNow());
        if (!await repository.TryUpdateAsync(owner, updated, version, cancellationToken))
            throw new LedgerConflictException("The category changed. Reload and retry with its current version.");
        return updated;
    }, cancellationToken);
}
