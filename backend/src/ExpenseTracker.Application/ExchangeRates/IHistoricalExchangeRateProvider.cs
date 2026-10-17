namespace ExpenseTracker.Application.ExchangeRates;

public interface IHistoricalExchangeRateProvider
{
    string Provider { get; }
    string DataSetVersion { get; }
    Task<HistoricalRateResult> GetAsync(HistoricalRateRequest request, CancellationToken cancellationToken);
}
