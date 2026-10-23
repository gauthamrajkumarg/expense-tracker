using ExpenseTracker.Application.DemoData;
using ExpenseTracker.Application.Transactions;
using MongoDB.Bson.Serialization.Attributes;

namespace ExpenseTracker.Infrastructure.Persistence.Ledger;

public sealed class DemoSeedMarkerDocument
{
    [BsonId] public string Id { get; init; } = Guid.NewGuid().ToString("D");
    [BsonElement("owner")] public required LedgerOwnerDocument Owner { get; init; }
    [BsonElement("dataSetVersion")] public required string DataSetVersion { get; init; }
    [BsonElement("status")] public required string Status { get; init; }
    [BsonElement("accountIds")] public string[] AccountIds { get; init; } = [];
    [BsonElement("categoryIds")] public string[] CategoryIds { get; init; } = [];
    [BsonElement("transactions")] public DemoSeedTransactionDocument[] Transactions { get; init; } = [];
    public DemoSeedState ToState() => new(DataSetVersion, Status, AccountIds.Select(Guid.Parse).ToArray(),
        CategoryIds.Select(Guid.Parse).ToArray(), Transactions.Select(x => x.ToCommand()).ToArray());
}

public sealed class DemoSeedTransactionDocument
{
    public required string OperationId { get; init; }
    public required string AccountId { get; init; }
    public required string CategoryId { get; init; }
    public required string Amount { get; init; }
    public required string OccurredOn { get; init; }
    public string? Note { get; init; }
    public string? Currency { get; init; }
    public string? Merchant { get; init; }
    public CreateTransactionCommand ToCommand() => new(Guid.Parse(OperationId), Guid.Parse(AccountId), Guid.Parse(CategoryId),
        "expense", Amount, DateOnly.ParseExact(OccurredOn, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), Note, Currency, Merchant);
    public static DemoSeedTransactionDocument FromCommand(CreateTransactionCommand row) => new()
    {
        OperationId = row.OperationId.ToString("D"),
        AccountId = row.AccountId.ToString("D"),
        CategoryId = row.CategoryId.ToString("D"),
        Amount = row.Amount,
        OccurredOn = row.OccurredOn.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
        Note = row.Note,
        Currency = row.Currency,
        Merchant = row.Merchant
    };
}
