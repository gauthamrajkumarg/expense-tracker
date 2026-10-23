namespace ExpenseTracker.Application.ExchangeRates;

public interface IExchangeRateCache
{
    Task<HistoricalRateCacheEntry?> FindAsync(HistoricalRateCacheKey key, CancellationToken cancellationToken);
    Task StoreAsync(HistoricalRateCacheEntry entry, CancellationToken cancellationToken);
}
