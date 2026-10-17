using ExpenseTracker.Application.Identity;
using ExpenseTracker.Domain.Profiles;

namespace ExpenseTracker.Application.Profiles;

public interface IUserProfileRepository
{
    Task<UserProfile?> FindAsync(UserIdentity identity, CancellationToken cancellationToken);

    // Atomically persists the candidate only when this owner has no profile.
    Task<UserProfile> GetOrCreateAsync(UserIdentity identity, UserProfile candidate, CancellationToken cancellationToken);

    // Returns false when the owner's current profile no longer matches the expected version.
    Task<bool> TryUpdateAsync(UserIdentity identity, UserProfile profile, long expectedVersion, CancellationToken cancellationToken);
}
