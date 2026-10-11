using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Money;

namespace ExpenseTracker.Domain.Profiles;

public sealed record UserProfile
{
    private UserProfile(Guid id, OwnerKey ownerKey, string? displayName, string? email,
        CurrencyCode? homeCurrency, DateTimeOffset createdAt, DateTimeOffset updatedAt, long version)
    {
        Id = id;
        OwnerKey = ownerKey;
        DisplayName = displayName;
        Email = email;
        HomeCurrency = homeCurrency;
        CreatedAt = createdAt;
        UpdatedAt = updatedAt;
        Version = version;
    }

    public Guid Id { get; }
    public OwnerKey OwnerKey { get; }
    public string? DisplayName { get; }
    public string? Email { get; }
    public CurrencyCode? HomeCurrency { get; }
    public DateTimeOffset CreatedAt { get; }
    public DateTimeOffset UpdatedAt { get; }
    public long Version { get; }

    public static UserProfile Bootstrap(OwnerKey ownerKey, DateTimeOffset now, string? email = null) =>
        new(Guid.NewGuid(), ownerKey, null, email, null, now, now, 1);

    public UserProfile Update(string displayName, CurrencyCode homeCurrency, DateTimeOffset now)
    {
        var name = ValidateDisplayName(displayName);
        ArgumentNullException.ThrowIfNull(homeCurrency);
        return new UserProfile(Id, OwnerKey, name, Email, homeCurrency, CreatedAt, now, checked(Version + 1));
    }

    public static string ValidateDisplayName(string displayName)
    {
        var name = displayName?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 100)
            throw new DomainValidationException("displayName", "Display name must contain between 1 and 100 characters.");
        return name;
    }

    public static UserProfile Rehydrate(Guid id, OwnerKey ownerKey, string? displayName, string? email,
        CurrencyCode? homeCurrency, DateTimeOffset createdAt, DateTimeOffset updatedAt, long version)
    {
        if (id == Guid.Empty || version < 1)
            throw new DomainValidationException("profile", "The stored profile is invalid.");
        return new UserProfile(id, ownerKey, displayName, email, homeCurrency, createdAt, updatedAt, version);
    }
}
