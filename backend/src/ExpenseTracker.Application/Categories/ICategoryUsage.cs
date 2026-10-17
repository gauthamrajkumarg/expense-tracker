using ExpenseTracker.Application.Identity;

namespace ExpenseTracker.Application.Categories;

// Include soft-deleted historical references when deciding whether a type may change.
public interface ICategoryUsage
{
    Task<bool> IsReferencedAsync(UserIdentity owner, Guid categoryId, CancellationToken cancellationToken);
}
