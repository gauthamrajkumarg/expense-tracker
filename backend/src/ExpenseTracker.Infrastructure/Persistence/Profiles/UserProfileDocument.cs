using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Money;
using ExpenseTracker.Domain.Profiles;
using MongoDB.Bson.Serialization.Attributes;

namespace ExpenseTracker.Infrastructure.Persistence.Profiles;

public sealed class UserProfileDocument
{
    // An embedded immutable owner is the primary key. Mongo's built-in unique _id index
    // enforces one profile per exact issuer/subject pair without a startup index migration.
    [BsonId]
    public required ProfileOwnerDocument Owner { get; init; }

    [BsonElement("profileId")]
    public required string ProfileId { get; init; }

    [BsonElement("displayName")]
    public string? DisplayName { get; init; }

    [BsonElement("email")]
    public string? Email { get; init; }

    [BsonElement("homeCurrency")]
    public string? HomeCurrency { get; init; }

    [BsonElement("createdAt")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime CreatedAt { get; init; }

    [BsonElement("updatedAt")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime UpdatedAt { get; init; }

    [BsonElement("version")]
    public long Version { get; init; }

    public static UserProfileDocument FromDomain(UserProfile profile) => new()
    {
        Owner = new ProfileOwnerDocument { Issuer = profile.OwnerKey.Issuer, Subject = profile.OwnerKey.Subject },
        ProfileId = profile.Id.ToString("D"),
        DisplayName = profile.DisplayName,
        Email = profile.Email,
        HomeCurrency = profile.HomeCurrency?.Value,
        CreatedAt = profile.CreatedAt.UtcDateTime,
        UpdatedAt = profile.UpdatedAt.UtcDateTime,
        Version = profile.Version
    };

    public UserProfile ToDomain() => UserProfile.Rehydrate(Guid.Parse(ProfileId),
        OwnerKey.Create(Owner.Issuer, Owner.Subject), DisplayName, Email,
        HomeCurrency is null ? null : CurrencyCode.Create(HomeCurrency),
        new DateTimeOffset(CreatedAt, TimeSpan.Zero), new DateTimeOffset(UpdatedAt, TimeSpan.Zero), Version);
}

public sealed class ProfileOwnerDocument
{
    [BsonElement("issuer")]
    public required string Issuer { get; init; }

    [BsonElement("subject")]
    public required string Subject { get; init; }
}
