using ExpenseTracker.Application.Identity;
using ExpenseTracker.Domain.Categories;

namespace ExpenseTracker.Application.Categories;

public interface ICategoryRepository
{
    Task<IReadOnlyList<Category>> ListAsync(UserIdentity owner, string? type, bool includeArchived, CancellationToken cancellationToken);
    Task<Category?> FindAsync(UserIdentity owner, Guid id, CancellationToken cancellationToken);
    Task CreateAsync(UserIdentity owner, Category category, CancellationToken cancellationToken);
    Task<bool> TryUpdateAsync(UserIdentity owner, Category category, long expectedVersion, CancellationToken cancellationToken);
}
