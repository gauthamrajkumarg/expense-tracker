using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Transactions;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Money;
using ExpenseTracker.Domain.Profiles;
using ExpenseTracker.Domain.Transactions;
using ExpenseTracker.Testing;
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

    [LiveLedgerFact]
    public async Task Seven_digit_provider_timestamps_survive_first_store_retry_concurrency_and_fresh_client()
    {
        await using var fixture = await Fixture.Create();
        var entry = await PreciseEntry();
        var cache = fixture.Cache();
        Assert.Null(await cache.FindAsync(entry.Key, default));
        await cache.StoreAsync(entry, default);
        await cache.StoreAsync(entry, default);
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => fixture.Cache().StoreAsync(entry, default)));
        using var freshClient = new MongoClient(fixture.Database.Client.Settings);
        var database = freshClient.GetDatabase(fixture.Database.DatabaseNamespace.DatabaseName);
        var fresh = new MongoExchangeRateCache(database, new LedgerIndexes(database));
        var hit = await fresh.FindAsync(entry.Key, default);
        Assert.NotNull(hit);
        Assert.Equal(DateTimeOffset.Parse("2026-10-16T11:00:00.1234567+00:00"), hit.Result.EffectiveAt);
        Assert.Equal(DateTimeOffset.Parse("2026-10-17T00:00:00.7654321+00:00"), hit.Result.RetrievedAt);
        Assert.Equal(1, await database.GetCollection<BsonDocument>("exchangeRateCache").CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty));
    }

    [LiveLedgerFact]
    public async Task Legacy_bson_date_cache_rows_remain_readable_and_replayable()
    {
        await using var fixture = await Fixture.Create();
        var entry = await PreciseEntry();
        var effective = DateTimeOffset.Parse("2026-10-16T11:00:00.123+00:00");
        var retrieved = DateTimeOffset.Parse("2026-10-17T00:00:00.765+00:00");
        await fixture.Database.GetCollection<BsonDocument>("exchangeRateCache").InsertOneAsync(new BsonDocument
        {
            ["_id"] = Guid.NewGuid().ToString("N"),
            ["provider"] = entry.Key.Provider,
            ["dataSetVersion"] = entry.Key.DataSetVersion,
            ["sourceCurrency"] = "USD",
            ["targetCurrency"] = "THB",
            ["effectiveDate"] = "2026-10-16",
            ["status"] = "Available",
            ["rate"] = "35.25",
            ["effectiveAt"] = new BsonDateTime(effective.UtcDateTime),
            ["retrievedAt"] = new BsonDateTime(retrieved.UtcDateTime),
            ["reason"] = BsonNull.Value,
            ["derivation"] = "direct"
        });
        var hit = await fixture.Cache().FindAsync(entry.Key, default);
        Assert.NotNull(hit); Assert.Equal(effective, hit.Result.EffectiveAt); Assert.Equal(retrieved, hit.Result.RetrievedAt);
        await fixture.Cache().StoreAsync(hit, default);
    }

    [LiveLedgerFact]
    public async Task Cache_miss_and_fresh_client_hit_snapshots_preserve_identical_exact_provenance()
    {
        await using var fixture = await Fixture.Create();
        var owner = new UserIdentity("issuer", "owner"); var clock = new PreciseClock();
        var accounts = new InMemoryFinancialAccountRepository(); var categories = new InMemoryCategoryRepository();
        var transactions = new InMemoryTransactionRepository(accounts, categories);
        var snapshots = new MongoTransactionNormalizationRepository(fixture.Database, new LedgerIndexes(fixture.Database));
        var profiles = new InMemoryUserProfileRepository(); var ownerKey = OwnerKey.Create(owner.Issuer, owner.Subject);
        var profile = await profiles.GetOrCreateAsync(owner, UserProfile.Bootstrap(ownerKey, clock.GetUtcNow()), default);
        await profiles.TryUpdateAsync(owner, profile.Update("Synthetic", CurrencyCode.Create("THB"), clock.GetUtcNow()), profile.Version, default);
        var account = ExpenseTracker.Domain.Accounts.FinancialAccount.Create(ownerKey, "Synthetic USD", "cash", CurrencyCode.Create("USD"), MoneyAmount.Create(0), clock.GetUtcNow());
        await accounts.CreateAsync(owner, account, default);
        var category = (await categories.ListAsync(owner, "expense", false, default))[0];
        var transaction = FinancialTransaction.Create(ownerKey, account, category, "expense", MoneyAmount.Create(10), Date, null, clock.GetUtcNow());
        await transactions.CreateAsync(owner, transaction, default);
        await fixture.Database.GetCollection<TransactionDocument>("transactions").InsertOneAsync(TransactionDocument.FromDomain(transaction));
        var provider = new DeterministicHistoricalRateProvider(new() { FixtureJson = PreciseRates }, clock);
        var service = new TransactionNormalizationService(transactions, profiles, snapshots, provider, fixture.Cache(), clock);
        var miss = await service.NormalizeAsync(owner, transaction.Id, Guid.NewGuid(), default);
        using var freshClient = new MongoClient(fixture.Database.Client.Settings);
        var database = freshClient.GetDatabase(fixture.Database.DatabaseNamespace.DatabaseName);
        var cache = new MongoExchangeRateCache(database, new LedgerIndexes(database));
        var cachedService = new TransactionNormalizationService(transactions, profiles, snapshots, new UnreachableProvider(), cache, clock);
        var hit = await cachedService.NormalizeAsync(owner, transaction.Id, Guid.NewGuid(), default);
        Assert.Equal("available", miss.Status); Assert.Equal("available", hit.Status);
        Assert.Equal("352.50", hit.NormalizedAmount);
        Assert.Equal(DateTimeOffset.Parse("2026-10-16T11:00:00.1234567+00:00"), miss.EffectiveAt);
        Assert.Equal(DateTimeOffset.Parse("2026-10-17T00:00:00.7654321+00:00"), miss.RetrievedAt);
        Assert.Equal(miss.EffectiveAt, hit.EffectiveAt); Assert.Equal(miss.RetrievedAt, hit.RetrievedAt);
        Assert.Equal(miss.Rate, hit.Rate); Assert.Equal(miss.Provider, hit.Provider);
        Assert.Equal(miss.DataSetVersion, hit.DataSetVersion); Assert.Equal(miss.EffectiveDate, hit.EffectiveDate);
        Assert.Equal(miss.Derivation, hit.Derivation);
        Assert.Equal(transaction, await transactions.FindAsync(owner, transaction.Id, default));
        var freshSnapshots = new MongoTransactionNormalizationRepository(database, new LedgerIndexes(database));
        Assert.Equal(miss, await freshSnapshots.FindReplayAsync(owner, miss.OperationId, transaction.Id, 1, "THB", default));
        Assert.Equal(hit, await freshSnapshots.FindReplayAsync(owner, hit.OperationId, transaction.Id, 1, "THB", default));
        Assert.Equal(2, await database.GetCollection<BsonDocument>("transactionNormalizations").CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty));
    }

    private sealed class UnreachableProvider : IHistoricalExchangeRateProvider
    {
        public string Provider => "deterministic-fixture";
        public string DataSetVersion => "v1";
        public Task<HistoricalRateResult> GetAsync(HistoricalRateRequest request, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("A persisted cache hit must not consult the provider.");
    }

    private const string PreciseRates = """
        {"dataSetVersion":"v1","rates":[{"sourceCurrency":"USD","targetCurrency":"THB","effectiveDate":"2026-10-16",
        "status":"available","rate":"35.25","effectiveAt":"2026-10-16T18:00:00.1234567+07:00"}]}
        """;
    private static async Task<HistoricalRateCacheEntry> PreciseEntry()
    {
        var provider = new DeterministicHistoricalRateProvider(new() { FixtureJson = PreciseRates }, new PreciseClock());
        var result = await provider.GetAsync(new("USD", "THB", Date), default);
        return new(Key("v1"), result);
    }
    private sealed class PreciseClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.Parse("2026-10-17T00:00:00.7654321+00:00");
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
