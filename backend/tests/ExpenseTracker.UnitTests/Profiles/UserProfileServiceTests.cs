using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Profiles;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Testing;
using Xunit;

namespace ExpenseTracker.UnitTests.Profiles;

public sealed class UserProfileServiceTests
{
    private static readonly UserIdentity Owner = new("issuer", "subject");

    [Fact]
    public async Task UserProfile_bootstrap_is_idempotent()
    {
        var service = new UserProfileService(new InMemoryUserProfileRepository(), TimeProvider.System);
        var first = await service.GetOrCreateAsync(Owner, CancellationToken.None);
        var second = await service.GetOrCreateAsync(Owner, CancellationToken.None);

        Assert.Equal(first.Id, second.Id);
        Assert.Equal(1, second.Version);
        Assert.Null(second.HomeCurrency);
    }

    [Fact]
    public async Task UserProfile_same_subject_in_different_issuers_is_isolated()
    {
        var service = new UserProfileService(new InMemoryUserProfileRepository(), TimeProvider.System);
        var first = await service.GetOrCreateAsync(Owner, CancellationToken.None);
        var second = await service.GetOrCreateAsync(new UserIdentity("other-issuer", "subject"), CancellationToken.None);

        Assert.NotEqual(first.Id, second.Id);
    }

    [Fact]
    public async Task UserProfile_update_changes_only_allowed_fields()
    {
        var service = new UserProfileService(new InMemoryUserProfileRepository(), TimeProvider.System);
        var original = await service.GetOrCreateAsync(Owner, CancellationToken.None);
        var updated = await service.UpdateAsync(Owner, new UpdateUserProfileCommand("Gautham", "thb", 1), CancellationToken.None);
        var stored = await service.GetOrCreateAsync(Owner, CancellationToken.None);

        Assert.Equal("Gautham", stored.DisplayName);
        Assert.Equal("THB", stored.HomeCurrency!.Value);
        Assert.Equal(2, stored.Version);
        Assert.Equal(original.Id, updated.Id);
        Assert.Equal(original.OwnerKey, updated.OwnerKey);
        Assert.Equal(original.Email, updated.Email);
        Assert.Equal(original.CreatedAt, updated.CreatedAt);
    }

    [Fact]
    public async Task UserProfile_update_preserves_existing_optional_email_metadata()
    {
        var repository = new InMemoryUserProfileRepository();
        var original = ExpenseTracker.Domain.Profiles.UserProfile.Bootstrap(
            OwnerKey.Create(Owner.Issuer, Owner.Subject), DateTimeOffset.UtcNow, "metadata@example.test");
        await repository.GetOrCreateAsync(Owner, original, CancellationToken.None);
        var service = new UserProfileService(repository, TimeProvider.System);

        var updated = await service.UpdateAsync(Owner,
            new UpdateUserProfileCommand("Name", "THB", 1), CancellationToken.None);

        Assert.Equal("metadata@example.test", updated.Email);
        Assert.Equal("metadata@example.test", (await service.GetOrCreateAsync(Owner, CancellationToken.None)).Email);
        Assert.Equal(original.Id, updated.Id);
    }

    [Fact]
    public async Task UserProfile_invalid_currency_does_not_write()
    {
        var service = new UserProfileService(new InMemoryUserProfileRepository(), TimeProvider.System);
        await service.GetOrCreateAsync(Owner, CancellationToken.None);

        var error = await Assert.ThrowsAsync<DomainValidationException>(() =>
            service.UpdateAsync(Owner, new UpdateUserProfileCommand("Gautham", "ZZZ", 1), CancellationToken.None));

        Assert.Equal("homeCurrency", error.Field);
        Assert.Equal(1, (await service.GetOrCreateAsync(Owner, CancellationToken.None)).Version);
    }

    [Fact]
    public async Task UserProfile_stale_version_cannot_overwrite()
    {
        var service = new UserProfileService(new InMemoryUserProfileRepository(), TimeProvider.System);
        await service.GetOrCreateAsync(Owner, CancellationToken.None);
        await service.UpdateAsync(Owner, new UpdateUserProfileCommand("First", "USD", 1), CancellationToken.None);

        await Assert.ThrowsAsync<ProfileConcurrencyException>(() =>
            service.UpdateAsync(Owner, new UpdateUserProfileCommand("Stale", "THB", 1), CancellationToken.None));

        var stored = await service.GetOrCreateAsync(Owner, CancellationToken.None);
        Assert.Equal("First", stored.DisplayName);
        Assert.Equal(2, stored.Version);
    }

    [Fact]
    public async Task UserProfile_update_never_reads_another_owner()
    {
        var service = new UserProfileService(new InMemoryUserProfileRepository(), TimeProvider.System);
        await service.GetOrCreateAsync(Owner, CancellationToken.None);
        await service.UpdateAsync(Owner, new UpdateUserProfileCommand("Private", "USD", 1), CancellationToken.None);

        var other = new UserIdentity("issuer", "other-subject");
        await Assert.ThrowsAsync<ProfileConcurrencyException>(() =>
            service.UpdateAsync(other, new UpdateUserProfileCommand("Attempt", "THB", 2), CancellationToken.None));

        var profile = await service.GetOrCreateAsync(other, CancellationToken.None);
        Assert.Null(profile.DisplayName);
        Assert.Equal(1, profile.Version);
        Assert.Equal("Private", (await service.GetOrCreateAsync(Owner, CancellationToken.None)).DisplayName);
    }

    [Fact]
    public async Task UserProfile_repository_compare_and_swap_rejects_lost_update()
    {
        var repository = new RejectUpdateRepository();
        var service = new UserProfileService(repository, TimeProvider.System);
        await service.GetOrCreateAsync(Owner, CancellationToken.None);

        await Assert.ThrowsAsync<ProfileConcurrencyException>(() =>
            service.UpdateAsync(Owner, new UpdateUserProfileCommand("Name", "USD", 1), CancellationToken.None));
    }

    [Fact]
    public async Task UserProfile_concurrent_bootstrap_returns_one_profile()
    {
        var service = new UserProfileService(new InMemoryUserProfileRepository(), TimeProvider.System);
        var profiles = await Task.WhenAll(Enumerable.Range(0, 20)
            .Select(_ => service.GetOrCreateAsync(Owner, CancellationToken.None)));

        Assert.Single(profiles.Select(profile => profile.Id).Distinct());
        Assert.All(profiles, profile => Assert.Equal(1, profile.Version));
    }

    [Fact]
    public async Task UserProfile_missing_version_is_invalid_before_bootstrap()
    {
        var repository = new InMemoryUserProfileRepository();
        var service = new UserProfileService(repository, TimeProvider.System);

        var error = await Assert.ThrowsAsync<DomainValidationException>(() =>
            service.UpdateAsync(Owner, new UpdateUserProfileCommand("Name", "USD", 0), CancellationToken.None));

        Assert.Equal("version", error.Field);
        Assert.Null(await repository.FindAsync(Owner, CancellationToken.None));
    }

    [Fact]
    public async Task UserProfile_cancelled_bootstrap_does_not_write()
    {
        var repository = new InMemoryUserProfileRepository();
        var service = new UserProfileService(repository, TimeProvider.System);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            service.GetOrCreateAsync(Owner, cancellation.Token));
        Assert.Null(await repository.FindAsync(Owner, CancellationToken.None));
    }

    private sealed class RejectUpdateRepository : IUserProfileRepository
    {
        private readonly InMemoryUserProfileRepository inner = new();

        public Task<ExpenseTracker.Domain.Profiles.UserProfile?> FindAsync(UserIdentity identity, CancellationToken cancellationToken) =>
            inner.FindAsync(identity, cancellationToken);

        public Task<ExpenseTracker.Domain.Profiles.UserProfile> GetOrCreateAsync(UserIdentity identity,
            ExpenseTracker.Domain.Profiles.UserProfile candidate, CancellationToken cancellationToken) =>
            inner.GetOrCreateAsync(identity, candidate, cancellationToken);

        public Task<bool> TryUpdateAsync(UserIdentity identity, ExpenseTracker.Domain.Profiles.UserProfile profile,
            long expectedVersion, CancellationToken cancellationToken) => Task.FromResult(false);
    }
}
