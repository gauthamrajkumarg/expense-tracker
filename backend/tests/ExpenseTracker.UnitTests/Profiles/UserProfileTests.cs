using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Money;
using ExpenseTracker.Domain.Profiles;
using Xunit;

namespace ExpenseTracker.UnitTests.Profiles;

public sealed class UserProfileTests
{
    [Fact]
    public void Profile_bootstrap_uses_issuer_and_subject_not_email()
    {
        var now = DateTimeOffset.Parse("2026-10-06T12:00:00Z");
        var first = UserProfile.Bootstrap(OwnerKey.Create("issuer-a", "subject-a"), now, email: "shared@example.test");
        var second = UserProfile.Bootstrap(OwnerKey.Create("issuer-a", "subject-b"), now, email: "shared@example.test");
        var third = UserProfile.Bootstrap(OwnerKey.Create("issuer-b", "subject-a"), now, email: "shared@example.test");

        Assert.NotEqual(first.OwnerKey, second.OwnerKey);
        Assert.NotEqual(first.OwnerKey, third.OwnerKey);
        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal("shared@example.test", first.Email);
        Assert.Equal(1, first.Version);
        Assert.Equal(now, first.CreatedAt);
        Assert.Null(first.DisplayName);
        Assert.Null(first.HomeCurrency);
    }

    [Fact]
    public void Profile_update_advances_version()
    {
        var created = DateTimeOffset.Parse("2026-10-06T12:00:00Z");
        var updated = created.AddMinutes(1);
        var profile = UserProfile.Bootstrap(OwnerKey.Create("issuer", "subject"), created);

        var result = profile.Update(" Gautham ", CurrencyCode.Create("THB"), updated);

        Assert.Equal(2, result.Version);
        Assert.Equal(1, profile.Version);
        Assert.Equal("Gautham", result.DisplayName);
        Assert.Equal("THB", result.HomeCurrency!.Value);
        Assert.Equal(created, result.CreatedAt);
        Assert.Equal(updated, result.UpdatedAt);
        Assert.Equal(profile.OwnerKey, result.OwnerKey);
        Assert.Equal(profile.Id, result.Id);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(null)]
    public void Profile_update_rejects_blank_display_name(string? name)
    {
        var profile = UserProfile.Bootstrap(OwnerKey.Create("issuer", "subject"), DateTimeOffset.UtcNow);
        Assert.Throws<DomainValidationException>(() => profile.Update(name!, CurrencyCode.Create("THB"), DateTimeOffset.UtcNow));
    }

    [Theory]
    [InlineData("", "subject")]
    [InlineData("issuer", " ")]
    public void OwnerKey_rejects_missing_identity(string issuer, string subject)
    {
        Assert.Throws<DomainValidationException>(() => OwnerKey.Create(issuer, subject));
    }

    [Fact]
    public void Profile_update_rejects_overlong_display_name()
    {
        var profile = UserProfile.Bootstrap(OwnerKey.Create("issuer", "subject"), DateTimeOffset.UtcNow);
        Assert.Throws<DomainValidationException>(() =>
            profile.Update(new string('a', 101), CurrencyCode.Create("THB"), DateTimeOffset.UtcNow));
    }

    [Fact]
    public void Profile_bootstrap_without_email_keeps_all_onboarding_fields_null()
    {
        var profile = UserProfile.Bootstrap(OwnerKey.Create("issuer", "subject"), DateTimeOffset.UtcNow);
        Assert.Null(profile.DisplayName);
        Assert.Null(profile.Email);
        Assert.Null(profile.HomeCurrency);
        Assert.Equal(1, profile.Version);
    }
}
