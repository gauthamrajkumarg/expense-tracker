using ExpenseTracker.Domain.Common;
namespace ExpenseTracker.Application.Transactions;

public sealed record TransactionNormalizationSnapshot(Guid Id, OwnerKey OwnerKey, Guid OperationId,
    Guid TransactionId, long TransactionVersion, string OriginalAmount, string SourceCurrency,
    string? NormalizedAmount, string TargetCurrency, string? Rate, string Provider, string DataSetVersion,
    DateOnly EffectiveDate, DateTimeOffset? EffectiveAt, DateTimeOffset RetrievedAt, DateTimeOffset CreatedAt,
    string RoundingRule, int Scale, string Status, string? Reason, string? Derivation);

public sealed record TransactionNormalizationView(TransactionNormalizationSnapshot Snapshot, bool BasisChanged,
    bool TransactionVersionCurrent = true);

public sealed record NormalizationOperation(Guid OperationId, string TargetCurrency);
public sealed record NormalizationContinuation(string Token, TransactionCursor Position);
public sealed record RecalculationPage(int Available, int SameCurrency, int Stale, int Unavailable, int Failed,
    string? ContinuationCursor, string TargetCurrency);
