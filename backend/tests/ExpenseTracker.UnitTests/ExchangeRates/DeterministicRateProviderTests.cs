using ExpenseTracker.Application.ExchangeRates;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Infrastructure.ExchangeRates;
using ExpenseTracker.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ExpenseTracker.UnitTests.ExchangeRates;

public sealed class DeterministicRateProviderTests
{
    private const string Fixture = """
        {"dataSetVersion":"v1","rates":[
          {"sourceCurrency":"USD","targetCurrency":"THB","effectiveDate":"2026-10-16","status":"available","rate":"35.25","effectiveAt":"2026-10-16T18:00:00Z"},
          {"sourceCurrency":"EUR","targetCurrency":"USD","effectiveDate":"2026-10-16","status":"available","rate":"1.25"},
          {"sourceCurrency":"USD","targetCurrency":"JPY","effectiveDate":"2026-10-15","status":"stale","rate":"150","reason":"rate_stale"},
          {"sourceCurrency":"GBP","targetCurrency":"THB","effectiveDate":"2026-10-16","status":"unavailable","reason":"rate_missing"}
        ]}
        """;

    private static readonly DateOnly Friday = new(2026, 10, 16);

    private static DeterministicHistoricalRateProvider Provider(string json = Fixture) =>
        new(new DeterministicRateOptions { FixtureJson = json }, TimeProvider.System);

    [Fact]
    public async Task Direct_rate_preserves_pair_date_timestamp_and_provenance()
    {
        var result = await Provider().GetAsync(new(" usd ", "thb", Friday), default);
        Assert.Equal(HistoricalRateStatus.Available, result.Status);
        Assert.Equal("35.25", result.Rate);
        Assert.Equal(Friday, result.EffectiveDate);
        Assert.Equal(new DateTimeOffset(2026, 10, 16, 18, 0, 0, TimeSpan.Zero), result.EffectiveAt);
        Assert.Equal("direct", result.Derivation);
        Assert.Equal(("USD", "THB"), (result.SourceCurrency, result.TargetCurrency));
    }

    [Fact]
    public async Task Inverse_uses_only_same_date_opposite_pair_and_quantizes_to_eighteen_places()
    {
        var result = await Provider().GetAsync(new("USD", "EUR", Friday), default);
        Assert.Equal(HistoricalRateStatus.Available, result.Status);
        Assert.Equal("0.8", result.Rate);
        Assert.Equal("inverse", result.Derivation);
        Assert.Equal(("USD", "EUR"), (result.SourceCurrency, result.TargetCurrency));
    }

    [Fact]
    public async Task Nonterminating_inverse_uses_midpoint_to_even_at_eighteen_places()
    {
        var provider = Provider("""{"dataSetVersion":"v1","rates":[{"sourceCurrency":"EUR","targetCurrency":"USD","effectiveDate":"2026-10-16","status":"available","rate":"3"}]}""");
        var result = await provider.GetAsync(new("USD", "EUR", Friday), default);
        Assert.Equal("0.333333333333333333", result.Rate);
    }

    [Fact]
    public async Task Inverse_below_supported_precision_is_unavailable_without_zero_rate()
    {
        var provider = Provider("""{"dataSetVersion":"v1","rates":[{"sourceCurrency":"EUR","targetCurrency":"USD","effectiveDate":"2026-10-16","status":"available","rate":"100000000000000000000"}]}""");
        var result = await provider.GetAsync(new("USD", "EUR", Friday), default);
        Assert.Equal(HistoricalRateStatus.Unavailable, result.Status);
        Assert.Null(result.Rate);
        Assert.Equal("rate_unrepresentable", result.Reason);
    }

    [Fact]
    public async Task Same_currency_is_one_without_fixture()
    {
        var result = await Provider().GetAsync(new("USD", "USD", Friday), default);
        Assert.Equal("1", result.Rate);
        Assert.Equal("same_currency", result.Derivation);
    }

    [Fact]
    public async Task Missing_weekend_and_date_boundary_never_use_nearest_date()
    {
        var provider = Provider();
        foreach (var date in new[] { Friday.AddDays(-1), Friday.AddDays(1), Friday.AddDays(2) })
        {
            var result = await provider.GetAsync(new("USD", "THB", date), default);
            Assert.Equal(HistoricalRateStatus.Unavailable, result.Status);
            Assert.Null(result.Rate);
            Assert.Equal(date, result.EffectiveDate);
            Assert.Equal("rate_missing", result.Reason);
        }
    }

    [Fact]
    public async Task Stale_and_explicitly_unavailable_are_not_usable_rates()
    {
        var provider = Provider();
        var stale = await provider.GetAsync(new("USD", "JPY", Friday.AddDays(-1)), default);
        Assert.Equal(HistoricalRateStatus.Stale, stale.Status);
        Assert.Equal("150", stale.Rate);
        Assert.Equal("rate_stale", stale.Reason);
        Assert.Equal("direct", stale.Derivation);
        var missing = await provider.GetAsync(new("GBP", "THB", Friday), default);
        Assert.Equal(HistoricalRateStatus.Unavailable, missing.Status);
        Assert.Null(missing.Rate);
        Assert.Equal("rate_missing", missing.Reason);
    }

    [Theory]
    [InlineData("{\"dataSetVersion\":\"v1\",\"rates\":[{\"sourceCurrency\":\"USD\",\"targetCurrency\":\"THB\",\"effectiveDate\":\"bad\",\"status\":\"available\",\"rate\":\"1\"}]}")]
    [InlineData("{\"dataSetVersion\":\"v1\",\"rates\":[{\"sourceCurrency\":\"ZZZ\",\"targetCurrency\":\"THB\",\"effectiveDate\":\"2026-10-16\",\"status\":\"available\",\"rate\":\"1\"}]}")]
    [InlineData("{\"dataSetVersion\":\"v1\",\"rates\":[{\"sourceCurrency\":\"USD\",\"targetCurrency\":\"THB\",\"effectiveDate\":\"2026-10-16\",\"status\":\"available\",\"rate\":\"0\"}]}")]
    [InlineData("{\"dataSetVersion\":\"v1\",\"rates\":[{\"sourceCurrency\":\"USD\",\"targetCurrency\":\"THB\",\"effectiveDate\":\"2026-10-16\",\"status\":\"available\",\"rate\":\"1.1234567890123456789\"}]}")]
    public void Invalid_fixture_is_rejected_at_creation(string json) =>
        Assert.ThrowsAny<Exception>(() => Provider(json));

    [Fact]
    public void Duplicate_fixture_key_is_rejected()
    {
        var duplicate = Fixture.Replace("{\"sourceCurrency\":\"EUR\"", "{\"sourceCurrency\":\"USD\"")
            .Replace("\"targetCurrency\":\"USD\"", "\"targetCurrency\":\"THB\"");
        Assert.Throws<DomainValidationException>(() => Provider(duplicate));
    }

    [Theory]
    [InlineData("2026-10-16T18:00:00")]
    [InlineData("2026-10-16")]
    [InlineData("2026-10-16T18:00:00+07")]
    public void Fixture_timestamp_without_explicit_timezone_is_rejected_at_startup(string timestamp)
    {
        var json = $$"""{"dataSetVersion":"v1","rates":[{"sourceCurrency":"USD","targetCurrency":"THB","effectiveDate":"2026-10-16","status":"available","rate":"35.25","effectiveAt":"{{timestamp}}"}]}""";
        Assert.Throws<DomainValidationException>(() => Provider(json));
    }

    [Fact]
    public async Task Fixture_timestamp_with_numeric_offset_is_preserved()
    {
        var provider = Provider("""{"dataSetVersion":"v1","rates":[{"sourceCurrency":"USD","targetCurrency":"THB","effectiveDate":"2026-10-16","status":"available","rate":"35.25","effectiveAt":"2026-10-16T18:00:00+07:00"}]}""");
        var result = await provider.GetAsync(new("USD", "THB", Friday), default);
        Assert.Equal(new DateTimeOffset(2026, 10, 16, 18, 0, 0, TimeSpan.FromHours(7)), result.EffectiveAt);
        Assert.Equal(TimeSpan.FromHours(7), result.EffectiveAt?.Offset);
    }

    [Fact]
    public async Task Cancellation_is_honored_before_lookup()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Provider().GetAsync(new("USD", "THB", Friday), source.Token));
    }

    [Fact]
    public async Task Default_registration_fails_closed_and_fixture_registration_replaces_it()
    {
        var services = new ServiceCollection();
        services.AddInfrastructure(new ConfigurationBuilder().Build());
        using (var production = services.BuildServiceProvider())
        {
            var provider = production.GetRequiredService<IHistoricalExchangeRateProvider>();
            Assert.Equal("not-configured", provider.Provider);
            var result = await provider.GetAsync(new("USD", "THB", Friday), default);
            Assert.Equal(HistoricalRateStatus.Unavailable, result.Status);
            Assert.Equal("provider_not_configured", result.Reason);
        }
        services.AddDeterministicHistoricalRates(Fixture);
        using var local = services.BuildServiceProvider();
        Assert.Equal("deterministic-fixture", local.GetRequiredService<IHistoricalExchangeRateProvider>().Provider);
    }

    [Fact]
    public void Malformed_fixture_blocks_service_registration_at_startup()
    {
        var services = new ServiceCollection();
        Assert.Throws<DomainValidationException>(() => services.AddDeterministicHistoricalRates("{}"));
    }
}
