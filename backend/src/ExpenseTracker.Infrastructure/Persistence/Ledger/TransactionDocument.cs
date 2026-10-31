using System.Globalization;
using ExpenseTracker.Domain.Money;
using ExpenseTracker.Domain.Transactions;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace ExpenseTracker.Infrastructure.Persistence.Ledger;

public sealed class TransactionDocument
{
    [BsonId] public required string Id { get; init; }
    [BsonElement("owner")] public required LedgerOwnerDocument Owner { get; init; }
    [BsonElement("accountId")] public required string AccountId { get; init; }
    [BsonElement("categoryId")] public required string CategoryId { get; init; }
    [BsonElement("transactionType")] public required string TransactionType { get; init; }
    [BsonElement("amount"), BsonRepresentation(BsonType.Decimal128)] public decimal Amount { get; init; }
    [BsonElement("currency")] public required string Currency { get; init; }
    [BsonElement("occurredOn")] public required string OccurredOn { get; init; }
    [BsonElement("note")] public string? Note { get; init; }
    [BsonElement("merchant")] public string? Merchant { get; init; }
    [BsonElement("normalizedMerchant")] public string? NormalizedMerchant { get; init; }
    [BsonElement("normalizedNote")] public string? NormalizedNote { get; init; }
    [BsonElement("categoryAssignmentSource")] public string CategoryAssignmentSource { get; init; } = "manual";
    [BsonElement("appliedRuleId"), BsonIgnoreIfNull] public string? AppliedRuleId { get; init; }
    [BsonElement("isDeleted")] public bool IsDeleted { get; init; }
    [BsonElement("createdAt"), BsonDateTimeOptions(Kind = DateTimeKind.Utc)] public DateTime CreatedAt { get; init; }
    [BsonElement("updatedAt"), BsonDateTimeOptions(Kind = DateTimeKind.Utc)] public DateTime UpdatedAt { get; init; }
    [BsonElement("version")] public long Version { get; init; }

    public static TransactionDocument FromDomain(FinancialTransaction transaction) => new()
    {
        Id = transaction.Id.ToString("D"),
        Owner = LedgerOwnerDocument.FromDomain(transaction.OwnerKey),
        AccountId = transaction.AccountId.ToString("D"),
        CategoryId = transaction.CategoryId.ToString("D"),
        TransactionType = transaction.TransactionType,
        Amount = transaction.Amount.Value,
        Currency = transaction.Currency.Value,
        OccurredOn = transaction.OccurredOn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        Note = transaction.Note,
        Merchant = transaction.Merchant,
        NormalizedMerchant = transaction.NormalizedMerchant,
        NormalizedNote = TransactionText.Normalize(transaction.Note),
        CategoryAssignmentSource = transaction.CategoryAssignmentSource,
        AppliedRuleId = transaction.AppliedRuleId?.ToString("D"),
        IsDeleted = transaction.IsDeleted,
        CreatedAt = transaction.CreatedAt.UtcDateTime,
        UpdatedAt = transaction.UpdatedAt.UtcDateTime,
        Version = transaction.Version
    };

    public FinancialTransaction ToDomain() => FinancialTransaction.Rehydrate(Guid.Parse(Id), Owner.ToDomain(),
        Guid.Parse(AccountId), Guid.Parse(CategoryId), TransactionType, MoneyAmount.Create(Amount), CurrencyCode.Create(Currency),
        DateOnly.ParseExact(OccurredOn, "yyyy-MM-dd", CultureInfo.InvariantCulture), Note, IsDeleted,
        new DateTimeOffset(CreatedAt, TimeSpan.Zero), new DateTimeOffset(UpdatedAt, TimeSpan.Zero), Version, Merchant,
        CategoryAssignmentSource, AppliedRuleId is null ? null : Guid.Parse(AppliedRuleId));
}
