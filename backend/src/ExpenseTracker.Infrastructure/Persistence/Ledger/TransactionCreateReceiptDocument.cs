using MongoDB.Bson.Serialization.Attributes;

namespace ExpenseTracker.Infrastructure.Persistence.Ledger;

// Immutable operation result. No TTL and no dependency on the current transaction document:
// edits/deletes and process restarts must never permit the same operation to create again.
public sealed class TransactionCreateReceiptDocument
{
    [BsonId] public string Id { get; init; } = Guid.NewGuid().ToString("D");
    [BsonElement("owner")] public required LedgerOwnerDocument Owner { get; init; }
    [BsonElement("operationId")] public required string OperationId { get; init; }
    [BsonElement("fingerprint")] public required string Fingerprint { get; init; }
    [BsonElement("transaction")] public required TransactionDocument Transaction { get; init; }
}
