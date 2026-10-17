using ExpenseTracker.Application.ExchangeRates;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Infrastructure.Persistence.Ledger;
using MongoDB.Driver;

namespace ExpenseTracker.Infrastructure.ExchangeRates;

public sealed class MongoExchangeRateCache(IMongoDatabase database, LedgerIndexes indexes) : IExchangeRateCache
{
    private readonly IMongoCollection<ExchangeRateCacheDocument> collection =
        database.GetCollection<ExchangeRateCacheDocument>("exchangeRateCache");

    public async Task<HistoricalRateCacheEntry?> FindAsync(HistoricalRateCacheKey key, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);
        await indexes.EnsureAsync(cancellationToken);
        var document = await collection.Find(Filter(key), new FindOptions { Collation = Collation.Simple })
            .FirstOrDefaultAsync(cancellationToken);
        return document?.ToEntry();
    }

    public async Task StoreAsync(HistoricalRateCacheEntry entry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        cancellationToken.ThrowIfCancellationRequested();
        // Unavailable results are per-attempt outcomes; persisting them would create
        // an unbounded negative cache that could mask a later successful lookup.
        if (entry.Result.Status == HistoricalRateStatus.Unavailable) return;
        await indexes.EnsureAsync(cancellationToken);
        var document = ExchangeRateCacheDocument.FromEntry(entry);
        var update = Builders<ExchangeRateCacheDocument>.Update
            .SetOnInsert(x => x.Id, document.Id)
            .SetOnInsert(x => x.Provider, document.Provider)
            .SetOnInsert(x => x.DataSetVersion, document.DataSetVersion)
            .SetOnInsert(x => x.SourceCurrency, document.SourceCurrency)
            .SetOnInsert(x => x.TargetCurrency, document.TargetCurrency)
            .SetOnInsert(x => x.EffectiveDate, document.EffectiveDate)
            .SetOnInsert(x => x.Status, document.Status)
            .SetOnInsert(x => x.Rate, document.Rate)
            .SetOnInsert(x => x.EffectiveAt, document.EffectiveAt)
            .SetOnInsert(x => x.RetrievedAt, document.RetrievedAt)
            .SetOnInsert(x => x.Reason, document.Reason)
            .SetOnInsert(x => x.Derivation, document.Derivation);
        try
        {
            await collection.UpdateOneAsync(Filter(entry.Key), update,
                new UpdateOptions { IsUpsert = true, Collation = Collation.Simple }, cancellationToken);
        }
        catch (MongoWriteException error) when (error.WriteError.Category == ServerErrorCategory.DuplicateKey)
        {
            // Another API instance inserted this exact key between the match and upsert.
        }
        var stored = await FindAsync(entry.Key, cancellationToken);
        if (stored is null || stored.Result.Status != entry.Result.Status ||
            stored.Result.Rate != entry.Result.Rate || stored.Result.EffectiveAt != entry.Result.EffectiveAt ||
            stored.Result.Reason != entry.Result.Reason || stored.Result.Derivation != entry.Result.Derivation)
            throw new DomainValidationException("rate", "Cached rate conflicts with the existing provider result.");
    }

    private static FilterDefinition<ExchangeRateCacheDocument> Filter(HistoricalRateCacheKey key) =>
        Builders<ExchangeRateCacheDocument>.Filter.Eq(x => x.Provider, key.Provider) &
        Builders<ExchangeRateCacheDocument>.Filter.Eq(x => x.DataSetVersion, key.DataSetVersion) &
        Builders<ExchangeRateCacheDocument>.Filter.Eq(x => x.SourceCurrency, key.SourceCurrency) &
        Builders<ExchangeRateCacheDocument>.Filter.Eq(x => x.TargetCurrency, key.TargetCurrency) &
        Builders<ExchangeRateCacheDocument>.Filter.Eq(x => x.EffectiveDate,
            key.EffectiveDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
}
