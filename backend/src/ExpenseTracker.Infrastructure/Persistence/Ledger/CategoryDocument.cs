using ExpenseTracker.Domain.Categories;
using MongoDB.Bson.Serialization.Attributes;

namespace ExpenseTracker.Infrastructure.Persistence.Ledger;

public sealed class CategoryDocument
{
    [BsonId]
    public required string Id { get; init; }
    [BsonElement("owner")]
    public LedgerOwnerDocument? Owner { get; init; }
    [BsonElement("name")]
    public required string Name { get; init; }
    [BsonElement("normalizedName")]
    public required string NormalizedName { get; init; }
    [BsonElement("transactionType")]
    public required string TransactionType { get; init; }
    [BsonElement("icon")]
    public string? Icon { get; init; }
    [BsonElement("colorToken")]
    public string? ColorToken { get; init; }
    [BsonElement("status")]
    public required string Status { get; init; }
    [BsonElement("createdAt"), BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime CreatedAt { get; init; }
    [BsonElement("updatedAt"), BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime UpdatedAt { get; init; }
    [BsonElement("version")]
    public long Version { get; init; }
    [BsonElement("referenceRevision")]
    public long ReferenceRevision { get; init; }

    public static CategoryDocument FromDomain(Category category) => new()
    {
        Id = category.Id.ToString("D"),
        Owner = category.OwnerKey is null ? null : LedgerOwnerDocument.FromDomain(category.OwnerKey),
        Name = category.Name,
        NormalizedName = category.NormalizedName,
        TransactionType = category.Type,
        Icon = category.Icon,
        ColorToken = category.ColorToken,
        Status = category.Status,
        CreatedAt = category.CreatedAt.UtcDateTime,
        UpdatedAt = category.UpdatedAt.UtcDateTime,
        Version = category.Version
    };

    public Category ToDomain() => Category.Rehydrate(Guid.Parse(Id), Owner?.ToDomain(), Name, TransactionType,
        Icon, ColorToken, Status == "archived", new DateTimeOffset(CreatedAt, TimeSpan.Zero),
        new DateTimeOffset(UpdatedAt, TimeSpan.Zero), Version);
}
