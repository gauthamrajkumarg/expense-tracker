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
    public void Unavailable_result_cannot_contain_a_substitute_rate()
    {
        var retrieved = new DateTimeOffset(2026, 10, 17, 12, 0, 0, TimeSpan.Zero);
        var result = new HistoricalRateResult(HistoricalRateStatus.Unavailable, null, "fixture", "v1", null,
            retrieved, "No rate for requested date.");

        Assert.Null(result.Rate);
        Assert.Null(result.EffectiveAt);
        Assert.Equal(HistoricalRateStatus.Unavailable, result.Status);
    }

    [Fact]
    public void Available_result_requires_positive_invariant_rate_and_effective_timestamp()
    {
        var effective = new DateTimeOffset(2026, 10, 17, 0, 0, 0, TimeSpan.Zero);
        var retrieved = effective.AddHours(1);
        var result = new HistoricalRateResult(HistoricalRateStatus.Available, "35.25", "fixture", "v1",
            effective, retrieved, null);

        Assert.Equal("35.25", result.Rate);
        Assert.Equal(effective, result.EffectiveAt);
        Assert.Throws<DomainValidationException>(() => new HistoricalRateResult(
            HistoricalRateStatus.Available, "0", "fixture", "v1", effective, retrieved, null));
        Assert.Throws<DomainValidationException>(() => new HistoricalRateResult(
            HistoricalRateStatus.Available, "1,000", "fixture", "v1", effective, retrieved, null));
    }

    [Fact]
    public void Result_rejects_unbounded_reason()
    {
        var retrieved = new DateTimeOffset(2026, 10, 17, 12, 0, 0, TimeSpan.Zero);

        Assert.Throws<DomainValidationException>(() => new HistoricalRateResult(
            HistoricalRateStatus.Unavailable, null, "fixture", "v1", null, retrieved, new string('x', 201)));
    }
}
