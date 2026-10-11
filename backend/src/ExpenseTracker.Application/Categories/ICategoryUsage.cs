using ExpenseTracker.Application.Identity;

namespace ExpenseTracker.Application.Categories;

// Task 3 replaces the default with an authoritative owner-scoped transaction lookup.
// Include soft-deleted historical references when deciding whether a type may change.
public interface ICategoryUsage
{
    Task<bool> IsReferencedAsync(UserIdentity owner, Guid categoryId, CancellationToken cancellationToken);
}

public sealed class UnusedCategoryUsage : ICategoryUsage
{
    public Task<bool> IsReferencedAsync(UserIdentity owner, Guid categoryId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(false);
    }
}
