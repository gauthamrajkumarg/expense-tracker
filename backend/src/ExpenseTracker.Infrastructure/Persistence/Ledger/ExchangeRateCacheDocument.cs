using ExpenseTracker.Application.ExchangeRates;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace ExpenseTracker.Infrastructure.Persistence.Ledger;

public sealed class ExchangeRateCacheDocument
{
    [BsonId]
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    [BsonElement("provider")]
    public required string Provider { get; init; }
    [BsonElement("dataSetVersion")]
    public required string DataSetVersion { get; init; }
    [BsonElement("sourceCurrency")]
    public required string SourceCurrency { get; init; }
    [BsonElement("targetCurrency")]
    public required string TargetCurrency { get; init; }
    [BsonElement("effectiveDate")]
    public required string EffectiveDate { get; init; }
    [BsonElement("status")]
    public required string Status { get; init; }
    [BsonElement("rate")]
    public string? Rate { get; init; }
    [BsonElement("effectiveAt")]
    // Strings retain all accepted ticks; the driver also reads legacy BSON dates.
    [BsonRepresentation(BsonType.String)]
    public DateTime? EffectiveAt { get; init; }
    [BsonElement("retrievedAt")]
    [BsonRepresentation(BsonType.String)]
    public required DateTime RetrievedAt { get; init; }
    [BsonElement("reason")]
    public string? Reason { get; init; }
    [BsonElement("derivation")]
    public string? Derivation { get; init; }

    public HistoricalRateCacheEntry ToEntry()
    {
        var date = DateOnly.ParseExact(EffectiveDate, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var key = new HistoricalRateCacheKey(Provider, DataSetVersion, SourceCurrency, TargetCurrency, date);
        var result = new HistoricalRateResult(Enum.Parse<HistoricalRateStatus>(Status), Rate, Provider,
            DataSetVersion, date, EffectiveAt is null ? null : new DateTimeOffset(DateTime.SpecifyKind(EffectiveAt.Value, DateTimeKind.Utc)),
            new DateTimeOffset(DateTime.SpecifyKind(RetrievedAt, DateTimeKind.Utc)), Reason,
            SourceCurrency, TargetCurrency, Derivation);
        return new HistoricalRateCacheEntry(key, result);
    }

    public static ExchangeRateCacheDocument FromEntry(HistoricalRateCacheEntry entry) => new()
    {
        Provider = entry.Key.Provider,
        DataSetVersion = entry.Key.DataSetVersion,
        SourceCurrency = entry.Key.SourceCurrency,
        TargetCurrency = entry.Key.TargetCurrency,
        EffectiveDate = entry.Key.EffectiveDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
        Status = entry.Result.Status.ToString(),
        Rate = entry.Result.Rate,
        EffectiveAt = entry.Result.EffectiveAt?.UtcDateTime,
        RetrievedAt = entry.Result.RetrievedAt.UtcDateTime,
        Reason = entry.Result.Reason,
        Derivation = entry.Result.Derivation
    };
}
