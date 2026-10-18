using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Transactions;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Money;
using ExpenseTracker.Domain.Transactions;
using ExpenseTracker.Infrastructure.Persistence.Ledger;
using MongoDB.Bson;
using MongoDB.Driver;
using Xunit;

namespace ExpenseTracker.IntegrationTests;

public sealed class TransactionNormalizationMongoTests
{
    private static readonly UserIdentity Owner = new("issuer", "owner");

    [LiveLedgerFact]
    public async Task Append_restart_and_concurrent_retries_preserve_original_and_unique_replay()
    {
        await using var f = await Fixture.Create();
        var before = await f.RawTransaction(); var snapshot = f.Snapshot();
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => f.Repository().AppendIfCurrentAsync(Owner, snapshot with { Id = Guid.NewGuid() }, default)));
        Assert.All(results, item => Assert.Equal(results[0], item));
        Assert.Equal(results[0], await f.RepositoryAfterCommand("unused", () => { }).FindCurrentAsync(Owner, f.Transaction.Id, 1, default));
        Assert.Equal(before, await f.RawTransaction()); Assert.Equal(1, await f.Count());
        var indexes = await (await f.Database.GetCollection<BsonDocument>("transactionNormalizations").Indexes.ListAsync()).ToListAsync();
        var unique = indexes.Single(x => x["name"] == "normalization_owner_operation_transaction_version_target");
        Assert.True(unique["unique"].AsBoolean);
        Assert.Equal(new[] { "owner.issuer", "owner.subject", "operationId", "transactionId", "transactionVersion", "targetCurrency" }, unique["key"].AsBsonDocument.Names);
    }

    [LiveLedgerFact]
    public async Task Current_read_retains_newest_basis_but_rejects_old_version_and_deleted_source()
    {
        await using var f = await Fixture.Create(); var repository = f.Repository();
        var first = f.Snapshot(); await repository.AppendIfCurrentAsync(Owner, first, default);
        var newer = f.Snapshot() with { TargetCurrency = "EUR", CreatedAt = first.CreatedAt.AddSeconds(1) };
        await repository.AppendIfCurrentAsync(Owner, newer, default);
        Assert.Equal(newer, await f.Repository().FindCurrentAsync(Owner, f.Transaction.Id, 1, default));
        await f.Database.GetCollection<TransactionDocument>("transactions").UpdateOneAsync(x => x.Id == f.Transaction.Id.ToString("D"), Builders<TransactionDocument>.Update.Set(x => x.Version, 2));
        Assert.Null(await repository.FindCurrentAsync(Owner, f.Transaction.Id, 1, default));
        Assert.Null(await repository.FindCurrentAsync(Owner, f.Transaction.Id, 2, default));
        Assert.Null(await repository.AppendIfCurrentAsync(Owner, f.Snapshot(), default));
        var nextVersion = f.Snapshot() with { TransactionVersion = 2 };
        await repository.AppendIfCurrentAsync(Owner, nextVersion, default);
        await f.Database.GetCollection<TransactionDocument>("transactions").UpdateOneAsync(x => x.Id == f.Transaction.Id.ToString("D"), Builders<TransactionDocument>.Update.Set(x => x.IsDeleted, true));
        Assert.Null(await repository.FindCurrentAsync(Owner, f.Transaction.Id, 2, default));
        Assert.Equal(3, await f.Count());
        Assert.Equal(first, await repository.FindReplayAsync(Owner, first.OperationId, first.TransactionId, 1, "THB", default));
    }

    [LiveLedgerFact]
    public async Task Exact_owner_keys_isolate_snapshots_operations_and_continuations_under_non_simple_default_collation()
    {
        await using var f = await Fixture.Create(); var repository = f.Repository(); var snapshot = f.Snapshot();
        await repository.AppendIfCurrentAsync(Owner, snapshot, default);
        await repository.GetOrCreateOperationAsync(Owner, new(snapshot.OperationId, "THB"), default);
        var token = await repository.GetOrCreateContinuationAsync(Owner, snapshot.OperationId, new(f.Transaction.OccurredOn, f.Transaction.Id), default);
        foreach (var other in new[] { new UserIdentity("ISSUER", "owner"), new UserIdentity("issuer", "OWNER"), new UserIdentity("issuer2", "owner") })
        {
            Assert.Null(await repository.FindCurrentAsync(other, f.Transaction.Id, 1, default));
            Assert.Null(await repository.FindReplayAsync(other, snapshot.OperationId, f.Transaction.Id, 1, "THB", default));
            Assert.Null(await repository.FindOperationAsync(other, snapshot.OperationId, default));
            Assert.Null(await repository.FindContinuationAsync(other, snapshot.OperationId, token.Token, default));
            await Assert.ThrowsAsync<InvalidOperationException>(() => repository.AppendIfCurrentAsync(other, snapshot, default));
        }
        Assert.Null(await repository.FindContinuationAsync(Owner, Guid.NewGuid(), token.Token, default));
    }

    [LiveLedgerFact]
    public async Task Operation_basis_and_continuation_are_durable_and_idempotent_under_concurrency()
    {
        await using var f = await Fixture.Create(); var operation = Guid.NewGuid();
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => f.Repository().GetOrCreateOperationAsync(Owner, new(operation, i % 2 == 0 ? "THB" : "EUR"), default)));
        Assert.All(results, result => Assert.Equal(results[0], result));
        Assert.Equal(results[0], await f.Repository().GetOrCreateOperationAsync(Owner, new(operation, "USD"), default));
        var position = new TransactionCursor(f.Transaction.OccurredOn, f.Transaction.Id);
        var tokens = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => f.Repository().GetOrCreateContinuationAsync(Owner, operation, position, default)));
        Assert.All(tokens, result => Assert.Equal(tokens[0], result));
        Assert.Equal(tokens[0], await f.Repository().FindContinuationAsync(Owner, operation, tokens[0].Token, default));
    }

    [LiveLedgerFact]
    public async Task Edit_after_snapshot_query_is_guarded_by_actual_live_version_query()
    {
        await using var f = await Fixture.Create();
        await f.Repository().AppendIfCurrentAsync(Owner, f.Snapshot(), default);
        var racing = f.RepositoryAfterCommand("find", () => f.Database.GetCollection<TransactionDocument>("transactions")
            .UpdateOne(x => x.Id == f.Transaction.Id.ToString("D"), Builders<TransactionDocument>.Update.Set(x => x.Version, 2)));
        Assert.Null(await racing.FindCurrentAsync(Owner, f.Transaction.Id, 1, default));
        Assert.Equal(1, await f.Count());
    }

    [LiveLedgerFact]
    public async Task Edit_after_insert_retains_audit_snapshot_without_exposing_it_as_current()
    {
        await using var f = await Fixture.Create();
        var racing = f.RepositoryAfterCommand("insert", () => f.Database.GetCollection<TransactionDocument>("transactions")
            .UpdateOne(x => x.Id == f.Transaction.Id.ToString("D"), Builders<TransactionDocument>.Update.Set(x => x.Version, 2)));
        Assert.Null(await racing.AppendIfCurrentAsync(Owner, f.Snapshot(), default));
        Assert.Equal(1, await f.Count());
        Assert.Null(await f.Repository().FindCurrentAsync(Owner, f.Transaction.Id, 2, default));
    }

    private sealed class Fixture(IMongoDatabase database, IMongoClient client, FinancialTransaction transaction) : IAsyncDisposable
    {
        public IMongoDatabase Database => database;
        public FinancialTransaction Transaction => transaction;
        private readonly LedgerIndexes indexes = new(database);
        public MongoTransactionNormalizationRepository Repository() => new(database, indexes);
        public MongoTransactionNormalizationRepository RepositoryAfterCommand(string command, Action action)
        {
            var settings = client.Settings.Clone();
            var invoked = 0;
            settings.ClusterConfigurator = builder => builder.Subscribe<MongoDB.Driver.Core.Events.CommandSucceededEvent>(message =>
            {
                if (message.CommandName != command) return;
                if (command == "find" && (!message.Reply.TryGetValue("cursor", out var cursor) ||
                    !cursor.AsBsonDocument["ns"].AsString.EndsWith(".transactionNormalizations", StringComparison.Ordinal))) return;
                if (Interlocked.Exchange(ref invoked, 1) == 0) action();
            });
            var freshDatabase = new MongoClient(settings).GetDatabase(database.DatabaseNamespace.DatabaseName);
            return new(freshDatabase, indexes);
        }
        public Task<long> Count() => database.GetCollection<BsonDocument>("transactionNormalizations").CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty);
        public Task<BsonDocument> RawTransaction() => database.GetCollection<BsonDocument>("transactions").Find(new BsonDocument("_id", transaction.Id.ToString("D"))).SingleAsync();
        public TransactionNormalizationSnapshot Snapshot() => new(Guid.NewGuid(), transaction.OwnerKey, Guid.NewGuid(), transaction.Id, 1,
            "10", "USD", "352.50", "THB", "35.25", "deterministic-fixture", "v1", transaction.OccurredOn, null,
            new(2026, 10, 17, 0, 0, 0, TimeSpan.Zero), new(2026, 10, 17, 0, 0, 0, TimeSpan.Zero), "midpoint_to_even", 2, "available", null, "direct");
        public static async Task<Fixture> Create()
        {
            var settings = MongoClientSettings.FromConnectionString(Environment.GetEnvironmentVariable("LEDGER_MONGO_CONNECTION_STRING") ?? "mongodb://127.0.0.1:27038/?replicaSet=rs0");
            settings.ServerSelectionTimeout = TimeSpan.FromSeconds(10); var client = new MongoClient(settings);
            var database = client.GetDatabase($"normalization_contract_{Guid.NewGuid():N}");
            foreach (var name in new[] { "transactionNormalizations", "normalizationOperations", "normalizationContinuations", "transactions" })
                await database.CreateCollectionAsync(name, new CreateCollectionOptions { Collation = new Collation("en", strength: CollationStrength.Secondary) });
            var transaction = FinancialTransaction.Rehydrate(Guid.NewGuid(), OwnerKey.Create(Owner.Issuer, Owner.Subject), Guid.NewGuid(), Guid.NewGuid(),
                "expense", MoneyAmount.Create(10), CurrencyCode.Create("USD"), new(2026, 10, 16), "Synthetic", false, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 1);
            await database.GetCollection<TransactionDocument>("transactions").InsertOneAsync(TransactionDocument.FromDomain(transaction));
            return new(database, client, transaction);
        }
        public ValueTask DisposeAsync() => new(client.DropDatabaseAsync(database.DatabaseNamespace.DatabaseName));
    }
}
