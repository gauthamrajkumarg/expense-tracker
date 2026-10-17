using ExpenseTracker.Application.ExchangeRates;
using ExpenseTracker.Domain.Common;
using Xunit;

namespace ExpenseTracker.UnitTests.ExchangeRates;

public sealed class ExchangeRateContractTests
{
    [Fact]
    public void Request_normalizes_codes_and_preserves_exact_effective_date()
    {
        var date = new DateOnly(2026, 10, 17);

        var request = new HistoricalRateRequest(" usd ", "thb", date);

        Assert.Equal("USD", request.SourceCurrency);
        Assert.Equal("THB", request.TargetCurrency);
        Assert.Equal(date, request.EffectiveDate);
    }

    [Fact]
    public void Cache_key_distinguishes_exact_dates_without_fallback()
    {
        var saturday = new HistoricalRateCacheKey("fixture", "v1", "USD", "THB", new DateOnly(2026, 10, 17));
        var friday = new HistoricalRateCacheKey("fixture", "v1", "USD", "THB", new DateOnly(2026, 10, 16));

        Assert.NotEqual(friday, saturday);
        Assert.Equal(new DateOnly(2026, 10, 17), saturday.EffectiveDate);
    }

    [Fact]
    public void Cache_entry_rejects_rate_from_another_effective_date()
    {
        var saturday = new HistoricalRateCacheKey("fixture", "v1", "USD", "THB", new DateOnly(2026, 10, 17));
        var friday = new DateOnly(2026, 10, 16);
        var retrieved = new DateTimeOffset(2026, 10, 17, 12, 0, 0, TimeSpan.Zero);
        var result = new HistoricalRateResult(HistoricalRateStatus.Available, "35.25", "fixture", "v1",
            friday, null, retrieved, null, "USD", "THB");

        Assert.Throws<DomainValidationException>(() => new HistoricalRateCacheEntry(saturday, result));
    }

    [Fact]
    public void Cache_entry_rejects_rate_from_another_currency_pair()
    {
        var date = new DateOnly(2026, 10, 16);
        var key = new HistoricalRateCacheKey("fixture", "v1", "USD", "THB", date);
        var result = new HistoricalRateResult(HistoricalRateStatus.Available, "35.25", "fixture", "v1",
            date, null, DateTimeOffset.UtcNow, null, "EUR", "THB", "direct");

        Assert.Throws<DomainValidationException>(() => new HistoricalRateCacheEntry(key, result));
    }

    [Fact]
    public void Result_rejects_missing_currency_pair()
    {
        var date = new DateOnly(2026, 10, 16);
        Assert.Throws<DomainValidationException>(() => new HistoricalRateResult(
            HistoricalRateStatus.Available, "35.25", "fixture", "v1", date, null,
            DateTimeOffset.UtcNow, null, null!, "THB"));
    }

    [Fact]
    public void Cache_entry_uses_explicit_rate_date_not_timestamp_calendar_date()
    {
        var saturday = new DateOnly(2026, 10, 17);
        var key = new HistoricalRateCacheKey("fixture", "v1", "USD", "THB", saturday);
        var fridayUtc = new DateTimeOffset(2026, 10, 16, 18, 0, 0, TimeSpan.Zero);
        var result = new HistoricalRateResult(HistoricalRateStatus.Available, "35.25", "fixture", "v1",
            saturday, fridayUtc, fridayUtc.AddHours(1), null, "USD", "THB");

        Assert.Equal(saturday, new HistoricalRateCacheEntry(key, result).Result.EffectiveDate);
    }

    [Fact]
    public void Unavailable_result_cannot_contain_a_substitute_rate()
    {
        var requestedDate = new DateOnly(2026, 10, 17);
        var retrieved = new DateTimeOffset(2026, 10, 17, 12, 0, 0, TimeSpan.Zero);
        var result = new HistoricalRateResult(HistoricalRateStatus.Unavailable, null, "fixture", "v1", requestedDate, null,
            retrieved, "No rate for requested date.", "USD", "THB");

        Assert.Null(result.Rate);
        Assert.Null(result.EffectiveAt);
        Assert.Equal(requestedDate, result.EffectiveDate);
        Assert.Equal(HistoricalRateStatus.Unavailable, result.Status);
    }

    [Fact]
    public void Available_result_requires_positive_invariant_rate_and_allows_missing_timestamp()
    {
        var effectiveDate = new DateOnly(2026, 10, 17);
        var retrieved = new DateTimeOffset(2026, 10, 17, 1, 0, 0, TimeSpan.Zero);
        var result = new HistoricalRateResult(HistoricalRateStatus.Available, "35.25", "fixture", "v1",
            effectiveDate, null, retrieved, null, "USD", "THB");

        Assert.Equal("35.25", result.Rate);
        Assert.Equal(effectiveDate, result.EffectiveDate);
        Assert.Null(result.EffectiveAt);
        Assert.Throws<DomainValidationException>(() => new HistoricalRateResult(
            HistoricalRateStatus.Available, "0", "fixture", "v1", effectiveDate, null, retrieved, null, "USD", "THB"));
        Assert.Throws<DomainValidationException>(() => new HistoricalRateResult(
            HistoricalRateStatus.Available, "1,000", "fixture", "v1", effectiveDate, null, retrieved, null, "USD", "THB"));
    }

    [Fact]
    public void Result_rejects_unbounded_reason()
    {
        var retrieved = new DateTimeOffset(2026, 10, 17, 12, 0, 0, TimeSpan.Zero);

        Assert.Throws<DomainValidationException>(() => new HistoricalRateResult(
            HistoricalRateStatus.Unavailable, null, "fixture", "v1", new DateOnly(2026, 10, 17), null,
            retrieved, new string('x', 201), "USD", "THB"));
    }
}
