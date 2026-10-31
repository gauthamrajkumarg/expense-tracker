using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Organization;
using ExpenseTracker.Infrastructure.Persistence.Ledger;
using MongoDB.Bson.Serialization.Attributes;

namespace ExpenseTracker.Infrastructure.Persistence.Organization;

public sealed class CategorizationRuleDocument
{
    [BsonId] public required string Id { get; init; }
    [BsonElement("owner")] public required LedgerOwnerDocument Owner { get; init; }
    [BsonElement("name")] public required string Name { get; init; }
    [BsonElement("matchField")] public required string MatchField { get; init; }
    [BsonElement("matchText")] public required string MatchText { get; init; }
    [BsonElement("transactionType")] public required string TransactionType { get; init; }
    [BsonElement("categoryId")] public required string CategoryId { get; init; }
    [BsonElement("priority")] public int Priority { get; init; }
    [BsonElement("isEnabled")] public bool IsEnabled { get; init; }
    [BsonElement("createdAt")] public DateTime CreatedAt { get; init; }
    [BsonElement("updatedAt")] public DateTime UpdatedAt { get; init; }
    [BsonElement("version")] public long Version { get; init; }

    public static CategorizationRuleDocument FromDomain(CategorizationRule rule) => new()
    {
        Id = rule.Id.ToString("D"),
        Owner = LedgerOwnerDocument.FromDomain(rule.OwnerKey),
        Name = rule.Name,
        MatchField = rule.MatchField,
        MatchText = rule.MatchText,
        TransactionType = rule.TransactionType,
        CategoryId = rule.CategoryId.ToString("D"),
        Priority = rule.Priority,
        IsEnabled = rule.IsEnabled,
        CreatedAt = rule.CreatedAt.UtcDateTime,
        UpdatedAt = rule.UpdatedAt.UtcDateTime,
        Version = rule.Version
    };

    public CategorizationRule ToDomain() => CategorizationRule.Rehydrate(Guid.Parse(Id), Owner.ToDomain(), Name,
        MatchField, MatchText, TransactionType, Guid.Parse(CategoryId), Priority, IsEnabled,
        new(CreatedAt, TimeSpan.Zero), new(UpdatedAt, TimeSpan.Zero), Version);
}
