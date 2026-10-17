namespace ExpenseTracker.Application.ExchangeRates;

public interface IHistoricalExchangeRateProvider
{
    Task<HistoricalRateResult> GetAsync(HistoricalRateRequest request, CancellationToken cancellationToken);
}
