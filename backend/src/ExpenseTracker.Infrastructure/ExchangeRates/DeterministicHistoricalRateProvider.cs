using System.Globalization;
using System.Numerics;
using ExpenseTracker.Application.ExchangeRates;

namespace ExpenseTracker.Infrastructure.ExchangeRates;

public sealed class DeterministicHistoricalRateProvider(DeterministicRateOptions options, TimeProvider clock)
    : IHistoricalExchangeRateProvider
{
    private readonly DeterministicRateFixture fixture = new(options.FixtureJson);

    public string Provider => "deterministic-fixture";
    public string DataSetVersion => fixture.DataSetVersion;

    public Task<HistoricalRateResult> GetAsync(HistoricalRateRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        var retrievedAt = clock.GetUtcNow();
        HistoricalRateResult result;
        if (request.SourceCurrency == request.TargetCurrency)
        {
            result = new(HistoricalRateStatus.Available, "1", Provider, DataSetVersion,
                request.EffectiveDate, null, retrievedAt, null,
                request.SourceCurrency, request.TargetCurrency, "same_currency");
        }
        else if (fixture.TryGet(request.SourceCurrency, request.TargetCurrency, request.EffectiveDate, out var direct))
        {
            result = new(direct!.Status, direct.Rate, Provider, DataSetVersion,
                request.EffectiveDate, direct.EffectiveAt, retrievedAt, direct.Reason,
                request.SourceCurrency, request.TargetCurrency, "direct");
        }
        else if (fixture.TryGet(request.TargetCurrency, request.SourceCurrency, request.EffectiveDate, out var opposite)
                 && opposite!.Status == HistoricalRateStatus.Available)
        {
            var inverse = Inverse(opposite.Rate!);
            result = inverse is null
                ? new(HistoricalRateStatus.Unavailable, null, Provider, DataSetVersion,
                    request.EffectiveDate, null, retrievedAt, "rate_unrepresentable",
                    request.SourceCurrency, request.TargetCurrency, "inverse")
                : new(HistoricalRateStatus.Available, inverse, Provider, DataSetVersion,
                    request.EffectiveDate, opposite.EffectiveAt, retrievedAt, null,
                    request.SourceCurrency, request.TargetCurrency, "inverse");
        }
        else
        {
            result = new(HistoricalRateStatus.Unavailable, null, Provider, DataSetVersion,
                request.EffectiveDate, null, retrievedAt, "rate_missing",
                request.SourceCurrency, request.TargetCurrency);
        }
        return Task.FromResult(result);
    }

    private static string? Inverse(string rate)
    {
        var point = rate.IndexOf('.');
        var scale = point < 0 ? 0 : rate.Length - point - 1;
        var digits = BigInteger.Parse(point < 0 ? rate : rate.Remove(point, 1), CultureInfo.InvariantCulture);
        var numerator = BigInteger.Pow(10, 18 + scale);
        var rounded = BigInteger.DivRem(numerator, digits, out var remainder);
        if (remainder * 2 > digits || remainder * 2 == digits && !rounded.IsEven) rounded++;
        if (rounded.IsZero) return null;
        var text = rounded.ToString(CultureInfo.InvariantCulture).PadLeft(19, '0');
        return (text[..^18] + "." + text[^18..]).TrimEnd('0').TrimEnd('.');
    }
}
