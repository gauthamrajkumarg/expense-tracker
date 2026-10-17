using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using ExpenseTracker.Application.ExchangeRates;
using ExpenseTracker.Domain.Common;

namespace ExpenseTracker.Infrastructure.ExchangeRates;

public sealed class DeterministicRateFixture
{
    private readonly Dictionary<(string Source, string Target, DateOnly Date), FixtureRate> rates = [];

    public DeterministicRateFixture(string json)
    {
        FixtureFile? file;
        try
        {
            file = JsonSerializer.Deserialize<FixtureFile>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web)
            {
                UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow
            });
        }
        catch (JsonException)
        {
            throw new DomainValidationException("fixture", "Historical rate fixture is invalid.");
        }
        if (file is null || file.DataSetVersion != "v1" || file.Rates is null)
            throw new DomainValidationException("fixture", "Historical rate fixture is invalid.");
        DataSetVersion = file.DataSetVersion;
        foreach (var item in file.Rates)
        {
            if (item is null || item.SourceCurrency is null || item.TargetCurrency is null ||
                item.EffectiveDate is null || !DateOnly.TryParseExact(item.EffectiveDate, "yyyy-MM-dd",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                throw new DomainValidationException("fixture", "Historical rate fixture entry is invalid.");
            var request = new HistoricalRateRequest(item.SourceCurrency, item.TargetCurrency, date);
            if (request.SourceCurrency != item.SourceCurrency || request.TargetCurrency != item.TargetCurrency ||
                request.SourceCurrency == request.TargetCurrency)
                throw new DomainValidationException("fixture", "Historical rate fixture pair must use canonical distinct currencies.");
            var status = item.Status switch
            {
                "available" => HistoricalRateStatus.Available,
                "stale" => HistoricalRateStatus.Stale,
                "unavailable" => HistoricalRateStatus.Unavailable,
                _ => throw new DomainValidationException("fixture", "Historical rate fixture status is invalid.")
            };
            if (item.Reason is not null && item.Reason is not ("rate_stale" or "rate_missing") ||
                status == HistoricalRateStatus.Stale && item.Reason != "rate_stale" ||
                status == HistoricalRateStatus.Unavailable && item.Reason != "rate_missing" ||
                status == HistoricalRateStatus.Available && item.Reason is not null)
                throw new DomainValidationException("fixture", "Historical rate fixture reason is invalid.");
            DateTimeOffset? effectiveAt = null;
            if (item.EffectiveAt is not null)
            {
                if (item.EffectiveAt.Length > 40 || !Regex.IsMatch(item.EffectiveAt,
                        @"\A\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d{1,7})?(?:Z|[+-]\d{2}:\d{2})\z",
                        RegexOptions.CultureInvariant) ||
                    !DateTimeOffset.TryParse(item.EffectiveAt, CultureInfo.InvariantCulture,
                        DateTimeStyles.RoundtripKind, out var parsed))
                    throw new DomainValidationException("fixture", "Historical rate fixture timestamp is invalid.");
                effectiveAt = parsed;
            }
            _ = new HistoricalRateResult(status, item.Rate, "deterministic-fixture", DataSetVersion,
                date, effectiveAt, DateTimeOffset.UnixEpoch, item.Reason,
                request.SourceCurrency, request.TargetCurrency, "direct");
            if (!rates.TryAdd((request.SourceCurrency, request.TargetCurrency, date),
                new FixtureRate(status, item.Rate, effectiveAt, item.Reason)))
                throw new DomainValidationException("fixture", "Historical rate fixture contains a duplicate pair and date.");
        }
    }

    public string DataSetVersion { get; }

    internal bool TryGet(string source, string target, DateOnly date, out FixtureRate? rate)
    {
        var found = rates.TryGetValue((source, target, date), out var value);
        rate = value;
        return found;
    }

    internal sealed record FixtureRate(HistoricalRateStatus Status, string? Rate, DateTimeOffset? EffectiveAt, string? Reason);

    private sealed class FixtureFile
    {
        public string? DataSetVersion { get; init; }
        public List<FixtureItem?>? Rates { get; init; }
    }

    private sealed class FixtureItem
    {
        public string? SourceCurrency { get; init; }
        public string? TargetCurrency { get; init; }
        public string? EffectiveDate { get; init; }
        public string? Status { get; init; }
        public string? Rate { get; init; }
        public string? EffectiveAt { get; init; }
        public string? Reason { get; init; }
    }
}
