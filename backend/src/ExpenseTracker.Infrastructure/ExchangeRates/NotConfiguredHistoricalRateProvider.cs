using ExpenseTracker.Application.ExchangeRates;

namespace ExpenseTracker.Infrastructure.ExchangeRates;

public sealed class NotConfiguredHistoricalRateProvider(TimeProvider clock) : IHistoricalExchangeRateProvider
{
    public string Provider => "not-configured";
    public string DataSetVersion => "none";

    public Task<HistoricalRateResult> GetAsync(HistoricalRateRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new HistoricalRateResult(HistoricalRateStatus.Unavailable, null, Provider,
            DataSetVersion, request.EffectiveDate, null, clock.GetUtcNow(), "provider_not_configured",
            request.SourceCurrency, request.TargetCurrency));
    }
}
