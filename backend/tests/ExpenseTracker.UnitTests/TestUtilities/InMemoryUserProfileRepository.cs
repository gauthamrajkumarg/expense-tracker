using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Profiles;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Profiles;

namespace ExpenseTracker.Testing;

internal sealed class InMemoryUserProfileRepository : IUserProfileRepository
{
    private readonly Dictionary<UserIdentity, UserProfile> profiles = [];
    private readonly object gate = new();

    public Task<UserProfile?> FindAsync(UserIdentity identity, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate) return Task.FromResult(profiles.GetValueOrDefault(identity));
    }

    public Task<UserProfile> GetOrCreateAsync(UserIdentity identity, UserProfile candidate, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        EnsureOwner(identity, candidate);
        lock (gate)
        {
            if (!profiles.TryGetValue(identity, out var profile)) profiles[identity] = profile = candidate;
            return Task.FromResult(profile);
        }
    }

    public Task<bool> TryUpdateAsync(UserIdentity identity, UserProfile profile, long expectedVersion, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        EnsureOwner(identity, profile);
        lock (gate)
        {
            if (!profiles.TryGetValue(identity, out var current) || current.Id != profile.Id || current.Version != expectedVersion)
                return Task.FromResult(false);
            profiles[identity] = profile;
            return Task.FromResult(true);
        }
    }

    private static void EnsureOwner(UserIdentity identity, UserProfile profile)
    {
        if (profile.OwnerKey != OwnerKey.Create(identity.Issuer, identity.Subject))
            throw new InvalidOperationException("Profile owner mismatch.");
    }
}
