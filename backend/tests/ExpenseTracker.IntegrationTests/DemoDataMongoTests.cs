using MongoDB.Driver.Core.Events;
using ExpenseTracker.Application.DemoData;
using ExpenseTracker.Infrastructure.Persistence.Ledger;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Money;
using ExpenseTracker.Domain.Profiles;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ExpenseTracker.Application.Accounts;
using ExpenseTracker.Application.Categories;
using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Profiles;
using ExpenseTracker.Application.Transactions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using Xunit;

namespace ExpenseTracker.IntegrationTests;

public sealed class DemoDataMongoTests
{
    private static readonly UserIdentity Owner = new("issuer", "demo-owner");

    [LiveLedgerFact]
    public async Task Profile_onboarding_then_concurrent_bootstrap_seeds_once_and_preserves_profile()
    {
        await using var f = await Fixture.Create();
        using (var scope = f.Factory.Services.CreateScope())
        {
            var profiles = scope.ServiceProvider.GetRequiredService<UserProfileService>();
            var initial = await profiles.GetOrCreateAsync(Owner, default);
            Assert.Null(initial.HomeCurrency);
            Assert.Equal(0, await f.Count("financialAccounts"));
            await profiles.UpdateAsync(Owner, new("Synthetic Developer", "THB", 1), default);
        }
        await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
        {
            using var scope = f.Factory.Services.CreateScope();
            var profile = await scope.ServiceProvider.GetRequiredService<UserProfileService>().GetOrCreateAsync(Owner, default);
            Assert.Equal("THB", profile.HomeCurrency?.Value);
            Assert.Equal(2, profile.Version);
        }));
        Assert.Equal(5, await f.Count("financialAccounts"));
        Assert.Equal(6, await f.Count("transactions"));
        Assert.Equal(1, await f.Count("demoSeedMarkers"));
        var statuses = await f.Database.GetCollection<BsonDocument>("transactionNormalizations").Find(FilterDefinition<BsonDocument>.Empty).ToListAsync();
        Assert.Equal(6, statuses.Count);
        Assert.Contains(statuses, x => x["status"] == "available");
        Assert.Contains(statuses, x => x["status"] == "same_currency");
        Assert.Contains(statuses, x => x["status"] == "stale");
        Assert.Contains(statuses, x => x["status"] == "unavailable");
    }

    [LiveLedgerFact]
    public async Task Existing_real_ledger_is_preserved_without_synthetic_writes()
    {
        await using var f = await Fixture.Create();
        using var scope = f.Factory.Services.CreateScope();
        var services = scope.ServiceProvider;
        var account = await services.GetRequiredService<FinancialAccountService>().CreateAsync(Owner, new("Real savings", "bank", "EUR", "123.45"), default);
        var before = await f.Database.GetCollection<BsonDocument>("financialAccounts").Find(FilterDefinition<BsonDocument>.Empty).SingleAsync();
        await services.GetRequiredService<UserProfileService>().UpdateAsync(Owner, new("Real Owner", "EUR", 1), default);
        Assert.Equal(1, await f.Count("financialAccounts"));
        Assert.Equal(0, await f.Count("transactions"));
        Assert.Equal(before, await f.Database.GetCollection<BsonDocument>("financialAccounts").Find(FilterDefinition<BsonDocument>.Empty).SingleAsync());
        Assert.Equal(1, await f.Count("demoSeedMarkers"));
    }

    [LiveLedgerFact]
    public async Task Concurrent_first_claims_converge_and_exact_owner_markers_survive_non_simple_default_collation()
    {
        await using var f = await Fixture.Create();
        await f.CompleteProfile(Owner);
        await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => f.Seed(Owner)));
        Assert.Equal(5, await f.Count("financialAccounts"));
        Assert.Equal(6, await f.Count("transactions"));
        Assert.Equal("complete", (await f.Marker(Owner))["status"]);
        foreach (var other in new[] { new UserIdentity("ISSUER", "demo-owner"), new UserIdentity("issuer", "DEMO-OWNER"), new UserIdentity("other-issuer", "demo-owner") })
        {
            await f.CompleteProfile(other);
            await f.Seed(other);
        }
        Assert.Equal(4, await f.Count("demoSeedMarkers"));
        Assert.Equal(24, await f.Count("transactions"));
        var indexes = await (await f.Database.GetCollection<BsonDocument>("demoSeedMarkers").Indexes.ListAsync()).ToListAsync();
        var index = indexes.Single(x => x["name"] == "demo_seed_owner_dataset");
        Assert.True(index["unique"].AsBoolean);
        Assert.Equal(new[] { "owner.issuer", "owner.subject", "dataSetVersion" }, index["key"].AsBsonDocument.Names);
    }

    [LiveLedgerFact]
    public async Task Failure_between_reference_creation_and_marker_commit_rolls_back_every_reference()
    {
        var failure = new SeedFailure { FailInsert = true };
        await using var f = await Fixture.Create(failure: failure);
        await f.CompleteProfile(Owner);
        await Assert.ThrowsAsync<InjectedCrash>(() => f.Seed(Owner));
        Assert.Equal(0, await f.Count("financialAccounts"));
        Assert.Equal(0, await f.Count("demoSeedMarkers"));
        Assert.Equal(0, await f.Database.GetCollection<BsonDocument>("categories").CountDocumentsAsync(new BsonDocument("owner.subject", Owner.Subject)));
        failure.FailInsert = false;
        await f.Seed(Owner);
        Assert.Equal(5, await f.Count("financialAccounts"));
        Assert.Equal(6, await f.Count("transactions"));
    }

    [LiveLedgerFact]
    public async Task Interrupted_transaction_phase_resumes_from_durable_receipts_without_rewriting_original_or_snapshot()
    {
        var failure = new SeedFailure { FailAfterFirstTransaction = true };
        await using var f = await Fixture.Create(failure: failure);
        await f.CompleteProfile(Owner);
        await Assert.ThrowsAsync<InjectedCrash>(() => f.Seed(Owner));
        var original = await f.Database.GetCollection<BsonDocument>("transactions").Find(FilterDefinition<BsonDocument>.Empty).SingleAsync();
        var snapshot = await f.Database.GetCollection<BsonDocument>("transactionNormalizations").Find(FilterDefinition<BsonDocument>.Empty).SingleAsync();
        Assert.Equal("pending", (await f.Marker(Owner))["status"]);
        failure.FailAfterFirstTransaction = false;
        // A new scope builds new seeder/repository/session instances, reloading only durable state.
        await f.Seed(Owner);
        Assert.Equal(6, await f.Count("transactions"));
        Assert.Equal(6, await f.Count("transactionCreateReceipts"));
        Assert.Equal(6, await f.Count("transactionNormalizations"));
        Assert.Equal(original, await f.Database.GetCollection<BsonDocument>("transactions").Find(new BsonDocument("_id", original["_id"])).SingleAsync());
        Assert.Equal(snapshot, await f.Database.GetCollection<BsonDocument>("transactionNormalizations").Find(new BsonDocument("_id", snapshot["_id"])).SingleAsync());
    }

    [LiveLedgerFact]
    public async Task Pending_seed_abandons_when_real_data_or_user_edits_appear()
    {
        foreach (var change in new[] { "account", "category", "transaction", "edit-account", "archive-account", "edit-category", "archive-category", "edit-transaction", "delete-transaction" })
        {
            var failure = new SeedFailure { FailAfterFirstTransaction = true };
            await using var f = await Fixture.Create(failure: failure);
            await f.CompleteProfile(Owner);
            await Assert.ThrowsAsync<InjectedCrash>(() => f.Seed(Owner));
            using (var scope = f.Factory.Services.CreateScope())
            {
                var provider = scope.ServiceProvider;
                var accountService = provider.GetRequiredService<FinancialAccountService>();
                var categoryService = provider.GetRequiredService<CategoryService>();
                var transactionService = provider.GetRequiredService<TransactionService>();
                var account = (await accountService.ListAsync(Owner, true, default))[0];
                var category = (await categoryService.ListAsync(Owner, null, true, default)).Single(x => !x.IsSystem);
                var raw = await f.Database.GetCollection<BsonDocument>("transactions").Find(FilterDefinition<BsonDocument>.Empty).SingleAsync();
                var transaction = await transactionService.GetAsync(Owner, Guid.Parse(raw["_id"].AsString), default);
                switch (change)
                {
                    case "account": await accountService.CreateAsync(Owner, new("Real", "cash", "THB", "0"), default); break;
                    case "category": await categoryService.CreateAsync(Owner, new("Real", "expense"), default); break;
                    case "transaction": await transactionService.CreateAsync(Owner, new(Guid.NewGuid(), account.Id, category.Id, "expense", "20", new(2026, 10, 16)), default); break;
                    case "edit-account": await accountService.UpdateAsync(Owner, account.Id, new("Edited by owner", account.Version), default); break;
                    case "archive-account": await accountService.ArchiveAsync(Owner, account.Id, account.Version, default); break;
                    case "edit-category": await categoryService.UpdateAsync(Owner, category.Id, new("Edited by owner", "expense", category.Version), default); break;
                    case "archive-category": await categoryService.ArchiveAsync(Owner, category.Id, category.Version, default); break;
                    case "edit-transaction": await transactionService.UpdateAsync(Owner, transaction.Id, new(transaction.AccountId, category.Id, "expense", "99", transaction.OccurredOn, transaction.Version), default); break;
                    case "delete-transaction": await transactionService.DeleteAsync(Owner, transaction.Id, transaction.Version, default); break;
                }
            }
            var before = await f.Ledger();
            failure.FailAfterFirstTransaction = false;
            await f.Seed(Owner);
            Assert.Equal("abandoned", (await f.Marker(Owner))["status"]);
            Assert.Equal(before, await f.Ledger());
        }
    }

    [LiveLedgerFact]
    public async Task Resume_guard_uses_one_snapshot_when_another_seed_row_commits_between_reads()
    {
        var failure = new SeedFailure { FailAfterFirstTransaction = true };
        await using var f = await Fixture.Create(failure: failure);
        await f.CompleteProfile(Owner);
        await Assert.ThrowsAsync<InjectedCrash>(() => f.Seed(Owner));
        failure.FailAfterFirstTransaction = false;
        using var otherScope = f.Factory.Services.CreateScope();
        var marker = await otherScope.ServiceProvider.GetRequiredService<IDemoSeedRepository>().FindAsync(Owner, DemoDataSeeder.DataSetVersion, default);
        failure.AfterReceiptRead = () => otherScope.ServiceProvider.GetRequiredService<TransactionService>()
            .CreateAsync(Owner, marker!.Transactions[1], default).GetAwaiter().GetResult();
        await f.Seed(Owner);
        Assert.Null(failure.AfterReceiptRead);
        Assert.Equal("complete", (await f.Marker(Owner))["status"]);
        Assert.Equal(6, await f.Count("transactions"));
    }

    private sealed class InjectedCrash : Exception;
    internal sealed class SeedFailure
    {
        public Action? AfterReceiptRead { get; set; }
        public bool FailInsert { get; set; }
        public bool FailAfterFirstTransaction { get; set; }
    }
    private sealed class FailingSeedRepository(MongoDemoSeedRepository inner, IMongoDatabase database, SeedFailure failure) : IDemoSeedRepository
    {
        public Task<DemoSeedState?> FindAsync(UserIdentity owner, string version, CancellationToken ct) => inner.FindAsync(owner, version, ct);
        public Task<bool> HasOwnedLedgerAsync(UserIdentity owner, CancellationToken ct) => inner.HasOwnedLedgerAsync(owner, ct);
        public async Task InsertAsync(UserIdentity owner, DemoSeedState state, CancellationToken ct)
        {
            await inner.InsertAsync(owner, state, ct);
            if (failure.FailInsert) throw new InjectedCrash();
        }
        public async Task<bool> CanResumeAsync(UserIdentity owner, DemoSeedState state, CancellationToken ct)
        {
            if (failure.FailAfterFirstTransaction && await database.GetCollection<BsonDocument>("transactions").CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty, cancellationToken: ct) > 0)
                throw new InjectedCrash();
            return await inner.CanResumeAsync(owner, state, ct);
        }
        public Task FinishAsync(UserIdentity owner, string version, string status, CancellationToken ct) => inner.FinishAsync(owner, version, status, ct);
    }

    internal sealed class Fixture(IMongoClient client, IMongoDatabase database, WebApplicationFactory<Program> factory) : IAsyncDisposable
    {
        public IMongoDatabase Database => database;
        public WebApplicationFactory<Program> Factory => factory;
        public Task<long> Count(string collection) => database.GetCollection<BsonDocument>(collection).CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty);
        public static async Task<Fixture> Create(string environment = "Test", string? flag = "true", SeedFailure? failure = null)
        {
            var connection = Environment.GetEnvironmentVariable("LEDGER_MONGO_CONNECTION_STRING") ?? "mongodb://127.0.0.1:27038/?replicaSet=rs0";
            var settings = MongoClientSettings.FromConnectionString(connection);
            if (failure is not null)
            {
                var receiptReads = new System.Collections.Concurrent.ConcurrentDictionary<int, bool>();
                settings.ClusterConfigurator = cluster =>
                {
                    cluster.Subscribe<CommandStartedEvent>(e =>
                    {
                        if (e.CommandName == "find" && e.Command["find"] == "transactionCreateReceipts") receiptReads[e.RequestId] = true;
                    });
                    cluster.Subscribe<CommandSucceededEvent>(e =>
                    {
                        if (!receiptReads.TryRemove(e.RequestId, out _) || failure.AfterReceiptRead is not { } action) return;
                        failure.AfterReceiptRead = null;
                        action();
                    });
                };
            }
            var client = new MongoClient(settings);
            var database = client.GetDatabase($"demo_contract_{Guid.NewGuid():N}");
            await database.CreateCollectionAsync("demoSeedMarkers", new CreateCollectionOptions { Collation = new Collation("en", strength: CollationStrength.Secondary) });
            var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment(environment);
                if (failure is not null) builder.ConfigureTestServices(services =>
                {
                    services.Replace(ServiceDescriptor.Singleton<IMongoClient>(client));
                    services.Replace(ServiceDescriptor.Singleton<IMongoDatabase>(database));
                    services.Replace(ServiceDescriptor.Scoped<IDemoSeedRepository>(provider => new FailingSeedRepository(
                        ActivatorUtilities.CreateInstance<MongoDemoSeedRepository>(provider), database, failure)));
                });
                builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["MongoDb:ConnectionString"] = connection,
                    ["MongoDb:DatabaseName"] = database.DatabaseNamespace.DatabaseName,
                    ["DemoData:Enabled"] = flag,
                    ["Authentication:Issuer"] = TestApiFactory.Issuer,
                    ["Authentication:MetadataAddress"] = TestApiFactory.Issuer + "/.well-known/openid-configuration",
                    ["Authentication:Audience"] = TestApiFactory.Audience,
                    ["KeycloakAdmin:BaseUrl"] = "https://identity.example.test",
                    ["KeycloakAdmin:Realm"] = "expense-tracker",
                    ["KeycloakAdmin:ClientId"] = "test",
                    ["KeycloakAdmin:ClientSecret"] = "synthetic-test-only",
                    ["ConnectionStrings:redis"] = "localhost:6379"
                }));
            });
            return new(client, database, factory);
        }
        public async Task CompleteProfile(UserIdentity owner)
        {
            using var scope = factory.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<IUserProfileRepository>().GetOrCreateAsync(owner,
                UserProfile.Bootstrap(OwnerKey.Create(owner.Issuer, owner.Subject), DateTimeOffset.UtcNow)
                    .Update("Synthetic Developer", CurrencyCode.Create("THB"), DateTimeOffset.UtcNow), default);
        }
        public async Task Seed(UserIdentity owner)
        {
            using var scope = factory.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<IDemoDataSeeder>().EnsureSeededAsync(owner, default);
        }
        public Task<BsonDocument> Marker(UserIdentity owner) => database.GetCollection<BsonDocument>("demoSeedMarkers")
            .Find(new BsonDocument { ["owner.issuer"] = owner.Issuer, ["owner.subject"] = owner.Subject }, new FindOptions { Collation = Collation.Simple }).SingleAsync();
        public async Task<string> Ledger()
        {
            var documents = new List<string>();
            foreach (var collection in new[] { "financialAccounts", "categories", "transactions", "transactionNormalizations" })
                documents.AddRange((await database.GetCollection<BsonDocument>(collection).Find(FilterDefinition<BsonDocument>.Empty).Sort(new BsonDocument("_id", 1)).ToListAsync()).Select(x => x.ToJson()));
            return string.Join("\n", documents);
        }
        public async ValueTask DisposeAsync() { await factory.DisposeAsync(); await client.DropDatabaseAsync(database.DatabaseNamespace.DatabaseName); }
    }
}
