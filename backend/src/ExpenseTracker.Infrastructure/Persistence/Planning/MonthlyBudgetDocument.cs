using ExpenseTracker.Domain.Planning;
using ExpenseTracker.Infrastructure.Persistence.Ledger;
using MongoDB.Bson.Serialization.Attributes;

namespace ExpenseTracker.Infrastructure.Persistence.Planning;

public sealed class MonthlyBudgetDocument
{
    [BsonId] public required string Id { get; init; }
    [BsonElement("owner")] public required LedgerOwnerDocument Owner { get; init; }
    [BsonElement("month")] public required string Month { get; init; }
    [BsonElement("amount")] public required string Amount { get; init; }
    [BsonElement("currency")] public required string Currency { get; init; }
    [BsonElement("createdAt")] public DateTime CreatedAt { get; init; }
    [BsonElement("updatedAt")] public DateTime UpdatedAt { get; init; }
    [BsonElement("version")] public long Version { get; init; }
    public static MonthlyBudgetDocument FromDomain(LedgerOwnerDocument owner, MonthlyBudget budget) => new()
    {
        Id = budget.Id.ToString("D"),
        Owner = owner,
        Month = budget.Month,
        Amount = budget.Amount,
        Currency = budget.Currency,
        CreatedAt = budget.CreatedAt.UtcDateTime,
        UpdatedAt = budget.UpdatedAt.UtcDateTime,
        Version = budget.Version
    };
    public MonthlyBudget ToDomain() => MonthlyBudget.Rehydrate(Guid.Parse(Id), Month, Amount, Currency,
        new DateTimeOffset(CreatedAt, TimeSpan.Zero), new DateTimeOffset(UpdatedAt, TimeSpan.Zero), Version);
}
