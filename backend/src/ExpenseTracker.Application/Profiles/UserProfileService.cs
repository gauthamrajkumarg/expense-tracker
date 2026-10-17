using ExpenseTracker.Application.Identity;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Money;
using ExpenseTracker.Domain.Profiles;

namespace ExpenseTracker.Application.Profiles;

public sealed class UserProfileService(IUserProfileRepository repository, TimeProvider timeProvider)
{
    public async Task<UserProfile> GetOrCreateAsync(UserIdentity identity, CancellationToken cancellationToken)
    {
        var owner = OwnerKey.Create(identity.Issuer, identity.Subject);
        var existing = await repository.FindAsync(identity, cancellationToken);
        return existing ?? await repository.GetOrCreateAsync(identity,
            UserProfile.Bootstrap(owner, timeProvider.GetUtcNow()), cancellationToken);
    }

    public async Task<UserProfile> UpdateAsync(UserIdentity identity, UpdateUserProfileCommand command,
        CancellationToken cancellationToken)
    {
        if (command.Version < 1)
            throw new DomainValidationException("version", "A positive profile version is required.");
        var currency = CurrencyCode.Create(command.HomeCurrency);
        // Validate before creating a profile so invalid requests have no persistence side effects.
        UserProfile.ValidateDisplayName(command.DisplayName);
        var current = await GetOrCreateAsync(identity, cancellationToken);
        if (current.Version != command.Version) throw new ProfileConcurrencyException();

        var updated = current.Update(command.DisplayName, currency, timeProvider.GetUtcNow());
        if (!await repository.TryUpdateAsync(identity, updated, command.Version, cancellationToken))
            throw new ProfileConcurrencyException();
        return updated;
    }
}
