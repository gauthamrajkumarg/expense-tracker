using ExpenseTracker.Domain.Accounts;
using ExpenseTracker.Domain.Money;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace ExpenseTracker.Infrastructure.Persistence.Ledger;

public sealed class FinancialAccountDocument
{
    [BsonId]
    public required string Id { get; init; }
    [BsonElement("owner")]
    public required LedgerOwnerDocument Owner { get; init; }
    [BsonElement("name")]
    public required string Name { get; init; }
    [BsonElement("normalizedName")]
    public required string NormalizedName { get; init; }
    [BsonElement("type")]
    public required string Type { get; init; }
    [BsonElement("currency")]
    public required string Currency { get; init; }
    [BsonElement("openingBalance"), BsonRepresentation(BsonType.Decimal128)]
    public decimal OpeningBalance { get; init; }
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

    public static FinancialAccountDocument FromDomain(FinancialAccount account) => new()
    {
        Id = account.Id.ToString("D"),
        Owner = LedgerOwnerDocument.FromDomain(account.OwnerKey),
        Name = account.Name,
        NormalizedName = account.NormalizedName,
        Type = account.Type,
        Currency = account.Currency.Value,
        OpeningBalance = account.OpeningBalance.Value,
        Status = account.Status,
        CreatedAt = account.CreatedAt.UtcDateTime,
        UpdatedAt = account.UpdatedAt.UtcDateTime,
        Version = account.Version
    };

    public FinancialAccount ToDomain() => FinancialAccount.Rehydrate(Guid.Parse(Id), Owner.ToDomain(), Name, Type,
        CurrencyCode.Create(Currency), MoneyAmount.Create(OpeningBalance), Status == "archived",
        new DateTimeOffset(CreatedAt, TimeSpan.Zero), new DateTimeOffset(UpdatedAt, TimeSpan.Zero), Version);
}
