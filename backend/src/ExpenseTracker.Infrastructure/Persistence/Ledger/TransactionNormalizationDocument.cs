using System.Globalization;
using ExpenseTracker.Application.Transactions;
using MongoDB.Bson.Serialization.Attributes;
namespace ExpenseTracker.Infrastructure.Persistence.Ledger;

public sealed class TransactionNormalizationDocument
{
    [BsonId] public required string Id { get; init; }
    [BsonElement("owner")] public required LedgerOwnerDocument Owner { get; init; }
    [BsonElement("operationId")] public required string OperationId { get; init; }
    [BsonElement("transactionId")] public required string TransactionId { get; init; }
    [BsonElement("transactionVersion")] public long TransactionVersion { get; init; }
    [BsonElement("originalAmount")] public required string OriginalAmount { get; init; }
    [BsonElement("sourceCurrency")] public required string SourceCurrency { get; init; }
    [BsonElement("normalizedAmount")] public string? NormalizedAmount { get; init; }
    [BsonElement("targetCurrency")] public required string TargetCurrency { get; init; }
    [BsonElement("rate")] public string? Rate { get; init; }
    [BsonElement("provider")] public required string Provider { get; init; }
    [BsonElement("dataSetVersion")] public required string DataSetVersion { get; init; }
    [BsonElement("effectiveDate")] public required string EffectiveDate { get; init; }
    [BsonElement("effectiveAt")] public string? EffectiveAt { get; init; }
    [BsonElement("retrievedAt")] public required string RetrievedAt { get; init; }
    [BsonElement("createdAt")] public required string CreatedAt { get; init; }
    [BsonElement("roundingRule")] public required string RoundingRule { get; init; }
    [BsonElement("scale")] public int Scale { get; init; }
    [BsonElement("status")] public required string Status { get; init; }
    [BsonElement("reason")] public string? Reason { get; init; }
    [BsonElement("derivation")] public string? Derivation { get; init; }

    public static TransactionNormalizationDocument FromSnapshot(TransactionNormalizationSnapshot s) => new()
    {
        Id = s.Id.ToString("D"),
        Owner = LedgerOwnerDocument.FromDomain(s.OwnerKey),
        OperationId = s.OperationId.ToString("D"),
        TransactionId = s.TransactionId.ToString("D"),
        TransactionVersion = s.TransactionVersion,
        OriginalAmount = s.OriginalAmount,
        SourceCurrency = s.SourceCurrency,
        NormalizedAmount = s.NormalizedAmount,
        TargetCurrency = s.TargetCurrency,
        Rate = s.Rate,
        Provider = s.Provider,
        DataSetVersion = s.DataSetVersion,
        EffectiveDate = s.EffectiveDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        EffectiveAt = s.EffectiveAt?.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
        RetrievedAt = s.RetrievedAt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
        CreatedAt = s.CreatedAt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
        RoundingRule = s.RoundingRule,
        Scale = s.Scale,
        Status = s.Status,
        Reason = s.Reason,
        Derivation = s.Derivation
    };
    public TransactionNormalizationSnapshot ToSnapshot() => new(Guid.Parse(Id), Owner.ToDomain(), Guid.Parse(OperationId),
        Guid.Parse(TransactionId), TransactionVersion, OriginalAmount, SourceCurrency, NormalizedAmount, TargetCurrency, Rate,
        Provider, DataSetVersion, DateOnly.ParseExact(EffectiveDate, "yyyy-MM-dd", CultureInfo.InvariantCulture),
        EffectiveAt is null ? null : DateTimeOffset.ParseExact(EffectiveAt, "O", CultureInfo.InvariantCulture),
        DateTimeOffset.ParseExact(RetrievedAt, "O", CultureInfo.InvariantCulture), DateTimeOffset.ParseExact(CreatedAt, "O", CultureInfo.InvariantCulture),
        RoundingRule, Scale, Status, Reason, Derivation);
}

public sealed class NormalizationOperationDocument
{
    [BsonId] public string Id { get; init; } = Guid.NewGuid().ToString("D");
    [BsonElement("owner")] public required LedgerOwnerDocument Owner { get; init; }
    [BsonElement("operationId")] public required string OperationId { get; init; }
    [BsonElement("targetCurrency")] public required string TargetCurrency { get; init; }
}

public sealed class NormalizationContinuationDocument
{
    [BsonId] public string Token { get; init; } = Guid.NewGuid().ToString("N");
    [BsonElement("owner")] public required LedgerOwnerDocument Owner { get; init; }
    [BsonElement("operationId")] public required string OperationId { get; init; }
    [BsonElement("position")] public required string Position { get; init; }
    public NormalizationContinuation ToContinuation() => new(Token, TransactionCursor.Decode(Position));
}
