using ExpenseTracker.Application.ExchangeRates;
using ExpenseTracker.Infrastructure.ExchangeRates;
using ExpenseTracker.Infrastructure.Persistence.Ledger;
using MongoDB.Bson;
using MongoDB.Driver;
using Xunit;

namespace ExpenseTracker.IntegrationTests;

public sealed class ExchangeRateMongoIntegrationTests
{
    private static readonly DateOnly Date = new(2026, 10, 16);

    [LiveLedgerFact]
    public async Task Miss_store_hit_and_new_instance_preserve_result()
    {
        await using var fixture = await Fixture.Create();
        var key = Key("v1");
        var first = fixture.Cache();
        Assert.Null(await first.FindAsync(key, default));
        await first.StoreAsync(Entry(key), default);
        var hit = await fixture.Cache().FindAsync(key, default);
        Assert.Equal("35.25", hit?.Result.Rate);
        Assert.Equal("direct", hit?.Result.Derivation);
        Assert.Equal(Date, hit?.Result.EffectiveDate);
    }

    [LiveLedgerFact]
    public async Task Concurrent_equivalent_upserts_converge_on_one_document_and_simple_unique_index()
    {
        await using var fixture = await Fixture.Create();
        var key = Key("v1");
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => fixture.Cache().StoreAsync(Entry(key), default)));
        Assert.Equal(1, await fixture.Database.GetCollection<BsonDocument>("exchangeRateCache")
            .CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty));
        var indexes = await (await fixture.Database.GetCollection<BsonDocument>("exchangeRateCache").Indexes.ListAsync()).ToListAsync();
        var index = indexes.Single(x => x["name"] == "exchange_rate_provider_version_pair_date");
        Assert.True(index["unique"].AsBoolean);
        Assert.Equal(new[] { "provider", "dataSetVersion", "sourceCurrency", "targetCurrency", "effectiveDate" }, index["key"].AsBsonDocument.Names);
        Assert.Null(await fixture.Cache().FindAsync(new("DETERMINISTIC-FIXTURE", "v1", "USD", "THB", Date), default));
    }

    [LiveLedgerFact]
    public async Task Canonical_pair_and_data_set_version_are_distinct_keys()
    {
        await using var fixture = await Fixture.Create();
        await fixture.Cache().StoreAsync(Entry(Key("v1")), default);
        Assert.Equal("35.25", (await fixture.Cache().FindAsync(new("deterministic-fixture", "v1", " usd ", "thb", Date), default))?.Result.Rate);
        Assert.Null(await fixture.Cache().FindAsync(Key("v2"), default));
        Assert.Null(await fixture.Cache().FindAsync(new("deterministic-fixture", "v1", "THB", "USD", Date), default));
    }

    [LiveLedgerFact]
    public async Task Unavailable_provider_failure_is_not_cached()
    {
        await using var fixture = await Fixture.Create();
        var key = Key("v1");
        var result = new HistoricalRateResult(HistoricalRateStatus.Unavailable, null, key.Provider, key.DataSetVersion,
            key.EffectiveDate, null, DateTimeOffset.UtcNow, "provider_failure", key.SourceCurrency, key.TargetCurrency);
        await fixture.Cache().StoreAsync(new(key, result), default);
        var hit = await fixture.Cache().FindAsync(key, default);
        Assert.Null(hit);
        Assert.Equal(0, await fixture.Database.GetCollection<BsonDocument>("exchangeRateCache")
            .CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty));
    }

    private static HistoricalRateCacheKey Key(string version) => new("deterministic-fixture", version, "USD", "THB", Date);
    private static HistoricalRateCacheEntry Entry(HistoricalRateCacheKey key) => new(key,
        new(HistoricalRateStatus.Available, "35.25", key.Provider, key.DataSetVersion, key.EffectiveDate,
            null, new DateTimeOffset(2026, 10, 17, 0, 0, 0, TimeSpan.Zero), null,
            key.SourceCurrency, key.TargetCurrency, "direct"));

    private sealed class Fixture(IMongoDatabase database, IMongoClient client) : IAsyncDisposable
    {
        public IMongoDatabase Database => database;
        public MongoExchangeRateCache Cache() => new(database, new LedgerIndexes(database));
        public static async Task<Fixture> Create()
        {
            var settings = MongoClientSettings.FromConnectionString(Environment.GetEnvironmentVariable("LEDGER_MONGO_CONNECTION_STRING") ?? "mongodb://localhost:27017/?replicaSet=rs0&directConnection=true");
            settings.ServerSelectionTimeout = TimeSpan.FromSeconds(10);
            var client = new MongoClient(settings);
            var database = client.GetDatabase($"rate_contract_{Guid.NewGuid():N}");
            var hello = await database.RunCommandAsync<BsonDocument>(new BsonDocument("hello", 1));
            Assert.True(hello.Contains("setName"), "Live ledger tests require a replica set.");
            await database.CreateCollectionAsync("exchangeRateCache", new CreateCollectionOptions
            {
                Collation = new Collation("en", strength: CollationStrength.Secondary)
            });
            return new(database, client);
        }
        public ValueTask DisposeAsync() => new(client.DropDatabaseAsync(database.DatabaseNamespace.DatabaseName));
    }
}
