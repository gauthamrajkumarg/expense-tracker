using System.Collections.Immutable;
using System.Text.Json;
using ExpenseTracker.Application.Accounts;
using ExpenseTracker.Application.Categories;
using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Imports;
using ExpenseTracker.Application.Ledger;
using ExpenseTracker.Application.Transactions;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using Xunit;

namespace ExpenseTracker.IntegrationTests;

public sealed class ImportCommitMongoTests
{
    private static readonly UserIdentity Owner = new("issuer", "owner");
    [LiveLedgerFact]
    public async Task Accepted_row_replay_is_atomic_and_same_job_equal_rows_do_not_invalidate_review()
    {
        await using var f = await Fixture.Create();
        var first = await f.Seed();
        await f.Row(first, 2, "key2");
        var accepted = await f.Commit(first, 1);
        Assert.Equal(ImportRowOutcome.Accepted, accepted.Outcome);
        var original = await f.Documents("transactions");
        var receipt = await f.Documents("transactionCreateReceipts");
        Assert.Equal(accepted, await f.Commit(first, 1));
        Assert.Equal(original, await f.Documents("transactions"));
        Assert.Equal(receipt, await f.Documents("transactionCreateReceipts"));
        Assert.Equal(ImportRowOutcome.Accepted, (await f.Commit(first, 2)).Outcome);
        Assert.Equal(2, await f.Count("transactions")); Assert.Equal(2, await f.Count("transactionCreateReceipts"));
        Assert.Equal(2, await f.Count("importClaims")); Assert.Equal(2, await f.Count("importResults"));
        var job = await f.Job(first); Assert.Equal(0, job["pending"].AsInt32); Assert.Equal(2, job["accepted"].AsInt32);
        Assert.Equal(1, job["correctedAccepted"].AsInt32);
    }
    [LiveLedgerFact]
    public async Task Hard_claim_precedes_changed_review_and_conflict_never_mutates_original()
    {
        await using var f = await Fixture.Create(); var first = await f.Seed();
        var accepted = await f.Commit(first, 1); var before = await f.Documents("transactions");
        var repeated = await f.Seed();
        var duplicate = await f.Commit(repeated, 1);
        Assert.Equal(ImportRowOutcome.Duplicate, duplicate.Outcome); Assert.Equal(accepted.TransactionId, duplicate.TransactionId);
        var conflict = await f.Seed(fingerprint: "different");
        Assert.Equal("source_identity_conflict", (await f.Commit(conflict, 1)).ReasonCode);
        Assert.Equal(before, await f.Documents("transactions")); Assert.Equal(1, await f.Count("importClaims"));
    }
    [LiveLedgerFact]
    public async Task External_match_after_confirmation_rejects_only_unseen_source_identity()
    {
        await using var f = await Fixture.Create(); var first = await f.Seed(); var second = await f.Seed(key: "other");
        await f.Commit(first, 1);
        Assert.Equal("review_changed", (await f.Commit(second, 1)).ReasonCode);
        Assert.Equal(1, await f.Count("transactions")); Assert.Equal(1, await f.Count("importClaims"));
    }
    [LiveLedgerFact]
    public async Task Stale_fence_and_foreign_owner_cannot_commit_or_change_progress()
    {
        await using var f = await Fixture.Create(); var lease = await f.Seed();
        await Assert.ThrowsAsync<LedgerConflictException>(() => f.Commit(lease with { FencingToken = Guid.NewGuid() }, 1));
        await Assert.ThrowsAsync<LedgerConflictException>(() => f.Commit(lease with { Owner = new("Issuer", "owner") }, 1));
        Assert.Equal(0, await f.Count("transactions")); Assert.Equal(0, await f.Count("importResults"));
        Assert.Equal(2, (await f.Job(lease))["pending"].AsInt32);
    }
    [LiveLedgerFact]
    public async Task Exclusion_and_changed_account_are_terminal_without_claims_or_receipts()
    {
        await using var f = await Fixture.Create(); var lease = await f.Seed();
        await f.Row(lease, 2, "excluded", excluded: true);
        await f.Database.GetCollection<BsonDocument>("financialAccounts").UpdateManyAsync(FilterDefinition<BsonDocument>.Empty, Builders<BsonDocument>.Update.Set("status", "archived"));
        Assert.Equal("reference_invalid", (await f.Commit(lease, 1)).ReasonCode);
        Assert.Equal("excluded", (await f.Commit(lease, 2)).ReasonCode);
        Assert.Equal(0, await f.Count("transactions")); Assert.Equal(0, await f.Count("importClaims")); Assert.Equal(0, await f.Count("transactionCreateReceipts"));
    }
    [LiveLedgerFact]
    public async Task Accepted_provenance_survives_frozen_row_cleanup()
    {
        await using var f = await Fixture.Create(); var lease = await f.Seed(); await f.Commit(lease, 1);
        Assert.Equal(0, await f.Count("importJobRows"));
        var result = await f.Database.GetCollection<BsonDocument>("importResults").Find(FilterDefinition<BsonDocument>.Empty).SingleAsync();
        var trace = JsonDocument.Parse(result["provenance"].AsString).RootElement;
        Assert.Equal("-12", trace.GetProperty("Original").GetProperty("Amount").GetString());
        Assert.Equal("12", trace.GetProperty("Command").GetProperty("Amount").GetString());
        Assert.False(trace.GetProperty("CorrectionApplied").GetBoolean());
        Assert.Equal(3, trace.EnumerateObject().Count());
    }
    [LiveLedgerFact]
    public async Task Unknown_commit_reconciles_actual_committed_result_and_rollback_leaves_no_claim()
    {
        await using var f = await Fixture.Create(); var lease = await f.Seed();
        await Assert.ThrowsAsync<InjectedFailure>(() => f.Commit(lease, 1, fault: "rollback"));
        foreach (var collection in new[] { "transactions", "transactionCreateReceipts", "importClaims", "importResults" }) Assert.Equal(0, await f.Count(collection));
        Assert.Equal(2, (await f.Job(lease))["pending"].AsInt32);
        Assert.Equal(ImportRowOutcome.Accepted, (await f.Commit(lease, 1, fault: "unknown")).Outcome);
        Assert.Equal(1, await f.Count("transactions")); Assert.Equal(1, await f.Count("importClaims"));
    }
    [LiveLedgerFact]
    public async Task Concurrent_external_identity_claims_produce_one_original_and_a_duplicate()
    {
        await using var f = await Fixture.Create(); var first = await f.Seed(); var second = await f.Seed();
        var barrier = new AsyncBarrier();
        var results = await Task.WhenAll(f.Commit(first, 1, barrier: barrier), f.Commit(second, 1, barrier: barrier));
        Assert.Single(results, x => x.Outcome == ImportRowOutcome.Accepted); Assert.Single(results, x => x.Outcome == ImportRowOutcome.Duplicate);
        Assert.Equal(1, await f.Count("transactions")); Assert.Equal(1, await f.Count("transactionCreateReceipts")); Assert.Equal(1, await f.Count("importClaims"));
    }
    [LiveLedgerFact]
    public async Task Concurrent_same_identity_different_content_records_conflict_without_a_second_original()
    {
        await using var f = await Fixture.Create(); var first = await f.Seed(); var second = await f.Seed(fingerprint: "different");
        var barrier = new AsyncBarrier();
        var results = await Task.WhenAll(f.Commit(first, 1, barrier: barrier), f.Commit(second, 1, barrier: barrier));
        Assert.Single(results, x => x.Outcome == ImportRowOutcome.Accepted);
        Assert.Single(results, x => x.Outcome == ImportRowOutcome.Rejected && x.ReasonCode == "source_identity_conflict");
        foreach (var name in new[] { "transactions", "transactionCreateReceipts", "importClaims" }) Assert.Equal(1, await f.Count(name));
        Assert.Equal(2, await f.Count("importResults"));
        foreach (var lease in new[] { first, second })
        {
            var job = await f.Job(lease); Assert.Equal(1, job["pending"].AsInt32);
            Assert.Equal(1, job["accepted"].AsInt32 + job["rejected"].AsInt32); Assert.Equal(0, job["duplicate"].AsInt32);
        }
    }
    [LiveLedgerFact]
    public async Task Concurrent_unreviewed_external_fingerprint_match_rejects_the_losing_distinct_identity()
    {
        await using var f = await Fixture.Create(); var first = await f.Seed(); var second = await f.Seed(key: "distinct");
        var barrier = new AsyncBarrier();
        var results = await Task.WhenAll(f.Commit(first, 1, barrier: barrier), f.Commit(second, 1, barrier: barrier));
        Assert.Single(results, x => x.Outcome == ImportRowOutcome.Accepted);
        Assert.Single(results, x => x.Outcome == ImportRowOutcome.Rejected && x.ReasonCode == "review_changed");
        Assert.Equal(1, await f.Count("transactions")); Assert.Equal(1, await f.Count("importClaims"));
    }
    [LiveLedgerFact]
    public async Task Claims_survive_original_edit_and_soft_delete_and_replays_preserve_bson()
    {
        await using var f = await Fixture.Create(); var first = await f.Seed(); var accepted = await f.Commit(first, 1);
        await f.EditAndDelete(accepted.TransactionId!.Value);
        var originals = await f.Documents("transactions"); var receipts = await f.Documents("transactionCreateReceipts");
        var repeated = await f.Seed(); Assert.Equal(ImportRowOutcome.Duplicate, (await f.Commit(repeated, 1)).Outcome);
        Assert.Equal(accepted, await f.Commit(first, 1));
        Assert.Equal(originals, await f.Documents("transactions")); Assert.Equal(receipts, await f.Documents("transactionCreateReceipts"));
        Assert.Equal(1, await f.Count("importClaims"));
    }
    [LiveLedgerFact]
    public async Task Category_archived_after_review_rejects_without_claim()
    {
        await using var f = await Fixture.Create(); var lease = await f.Seed(); await f.ChangeCategory(lease);
        Assert.Equal("reference_invalid", (await f.Commit(lease, 1)).ReasonCode);
        Assert.Equal(0, await f.Count("transactions")); Assert.Equal(0, await f.Count("importClaims")); Assert.Equal(0, await f.Count("transactionCreateReceipts"));
    }
    private sealed class InjectedFailure : Exception;
    private sealed class AsyncBarrier
    {
        private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int count;
        public async Task Wait() { if (Interlocked.Increment(ref count) == 2) ready.TrySetResult(); await ready.Task.WaitAsync(TimeSpan.FromSeconds(15)); }
    }
    private sealed class FaultCoordinator(ILedgerWriteCoordinator inner, string fault) : ILedgerWriteCoordinator
    {
        public async Task<T> ExecuteAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken ct)
        {
            var result = await inner.ExecuteAsync(async token => { var value = await operation(token); if (fault == "rollback") throw new InjectedFailure(); return value; }, ct);
            if (fault == "unknown") throw new InjectedFailure(); return result;
        }
    }
    private sealed class BarrierRepository(IImportExecutionRepository inner, AsyncBarrier barrier) : IImportExecutionRepository
    {
        private bool waited;
        public Task<ImportRowCommitResult?> ReadResultAsync(UserIdentity o, Guid j, int n, CancellationToken ct) => inner.ReadResultAsync(o, j, n, ct);
        public Task<Guid> ReadOperationIdAsync(UserIdentity o, Guid j, int n, CancellationToken ct) => inner.ReadOperationIdAsync(o, j, n, ct);
        public Task<ImportExecutionRow> FenceAndReadAsync(ImportJobLease l, int n, CancellationToken ct) => inner.FenceAndReadAsync(l, n, ct);
        public async Task<ImportHardIdentityMatch?> ReadClaimAsync(UserIdentity o, ImportExecutionRow r, CancellationToken ct)
        { var claim = await inner.ReadClaimAsync(o, r, ct); if (!waited) { waited = true; await barrier.Wait(); } return claim; }
        public Task<bool> GuardReviewAsync(ImportJobLease l, ImportExecutionRow r, CancellationToken ct) => inner.GuardReviewAsync(l, r, ct);
        public Task AcceptClaimAsync(ImportJobLease l, ImportExecutionRow r, Guid id, CancellationToken ct) => inner.AcceptClaimAsync(l, r, id, ct);
        public Task CompleteAsync(ImportJobLease l, ImportRowCommitResult r, CancellationToken ct) => inner.CompleteAsync(l, r, ct);
        public Task<ImportRowCommitResult?> ReconcileAsync(UserIdentity o, Guid j, int n, CancellationToken ct) => inner.ReconcileAsync(o, j, n, ct);
    }
    private sealed class Fixture(ServiceProvider services, IMongoClient client, IMongoDatabase database, Guid account, Guid source) : IAsyncDisposable
    {
        public IMongoDatabase Database => database;
        public static async Task<Fixture> Create()
        {
            var connection = Environment.GetEnvironmentVariable("LEDGER_MONGO_CONNECTION_STRING") ?? "mongodb://127.0.0.1:27038/?replicaSet=rs0";
            var client = new MongoClient(connection); var name = "import_commit_" + Guid.NewGuid().ToString("N"); var database = client.GetDatabase(name);
            foreach (var collection in new[] { "importJobs", "importJobRows", "importResults", "importClaims", "importFingerprintRevisions" })
                await database.CreateCollectionAsync(collection, new CreateCollectionOptions { Collation = new Collation("en", strength: CollationStrength.Secondary) });
            var services = new ServiceCollection().AddInfrastructure(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["MongoDb:ConnectionString"] = connection, ["MongoDb:DatabaseName"] = name }).Build()).BuildServiceProvider();
            using var scope = services.CreateScope();
            var account = await scope.ServiceProvider.GetRequiredService<FinancialAccountService>().CreateAsync(Owner, new("Wallet", "cash", "THB", "0"), default);
            return new(services, client, database, account.Id, Guid.NewGuid());
        }
        public async Task<ImportJobLease> Seed(string key = "key", string fingerprint = "financial")
        {
            var lease = new ImportJobLease(Guid.NewGuid(), Owner, Guid.NewGuid(), DateTimeOffset.UtcNow.AddMinutes(5));
            await database.GetCollection<BsonDocument>("importJobs").InsertOneAsync(new BsonDocument
            { { "_id", lease.JobId.ToString("D") }, { "owner", Owned(Owner) }, { "draftId", Guid.NewGuid().ToString("D") }, { "accountId", account.ToString("D") }, { "sourceId", source.ToString("D") },
                { "state", "running" }, { "fencingToken", lease.FencingToken.ToString("D") }, { "leaseExpiresAt", lease.ExpiresAt.UtcDateTime }, { "version", 1L }, { "total", 2 }, { "pending", 2 }, { "accepted", 0 }, { "duplicate", 0 }, { "rejected", 0 }, { "correctedAccepted", 0 } });
            await Row(lease, 1, key, fingerprint); return lease;
        }
        public Task Row(ImportJobLease lease, int number, string key, string fingerprint = "financial", bool excluded = false)
        {
            var operation = Guid.NewGuid(); var category = SystemCategories.All.First(x => x.Type == "expense").Id;
            var row = new ImportPreparedRow(number, operation, key, fingerprint, new(0, ImmutableArray<Guid>.Empty),
                new(operation, account, category, "expense", excluded ? "invalid" : "12", new(2026, 10, 1), Currency: "THB"),
                new("2026-10-01", "-12", null, null, null, null, null, null, null), number == 2, excluded, ImportDuplicateDecision.Keep);
            return database.GetCollection<BsonDocument>("importJobRows").InsertOneAsync(new BsonDocument { { "owner", Owned(Owner) }, { "jobId", lease.JobId.ToString("D") }, { "rowNumber", number }, { "payload", JsonSerializer.Serialize(row) } });
        }
        public async Task<ImportRowCommitResult> Commit(ImportJobLease lease, int row, string? fault = null, AsyncBarrier? barrier = null)
        {
            using var scope = services.CreateScope(); var provider = scope.ServiceProvider;
            IImportExecutionRepository repository = provider.GetRequiredService<IImportExecutionRepository>();
            if (barrier is not null) repository = new BarrierRepository(repository, barrier);
            ILedgerWriteCoordinator writes = provider.GetRequiredService<ILedgerWriteCoordinator>();
            if (fault is not null) writes = new FaultCoordinator(writes, fault);
            return await new ImportRowCommitter(repository, provider.GetRequiredService<TransactionCreationCore>(), provider.GetRequiredService<TransactionService>(), writes).CommitAsync(lease, row, default);
        }
        public async Task EditAndDelete(Guid id)
        {
            using var scope = services.CreateScope(); var service = scope.ServiceProvider.GetRequiredService<TransactionService>();
            var original = await service.GetAsync(Owner, id, default);
            var changed = await service.UpdateAsync(Owner, id, new(account, original.CategoryId, "expense", "15", original.OccurredOn, original.Version, Note: "changed"), default);
            await service.DeleteAsync(Owner, id, changed.Version, default);
        }
        public async Task ChangeCategory(ImportJobLease lease)
        {
            using var scope = services.CreateScope(); var category = await scope.ServiceProvider.GetRequiredService<CategoryService>().CreateAsync(Owner, new("Custom", "expense"), default);
            var rows = database.GetCollection<BsonDocument>("importJobRows"); var filter = new BsonDocument("jobId", lease.JobId.ToString("D"));
            var document = await rows.Find(filter).SingleAsync(); var row = JsonSerializer.Deserialize<ImportPreparedRow>(document["payload"].AsString)!;
            await rows.UpdateOneAsync(filter, Builders<BsonDocument>.Update.Set("payload", JsonSerializer.Serialize(row with { Command = row.Command with { CategoryId = category.Id } })));
            await database.GetCollection<BsonDocument>("categories").UpdateOneAsync(new BsonDocument("_id", category.Id.ToString("D")), Builders<BsonDocument>.Update.Set("status", "archived"));
        }
        public Task<BsonDocument> Job(ImportJobLease lease) => database.GetCollection<BsonDocument>("importJobs").Find(new BsonDocument("_id", lease.JobId.ToString("D"))).SingleAsync();
        public Task<long> Count(string collection) => database.GetCollection<BsonDocument>(collection).CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty);
        public async Task<string> Documents(string collection) => string.Join("\n", (await database.GetCollection<BsonDocument>(collection).Find(FilterDefinition<BsonDocument>.Empty).Sort(new BsonDocument("_id", 1)).ToListAsync()).Select(x => x.ToJson()));
        private static BsonDocument Owned(UserIdentity owner) => new() { { "issuer", owner.Issuer }, { "subject", owner.Subject } };
        public async ValueTask DisposeAsync() { await services.DisposeAsync(); await client.DropDatabaseAsync(database.DatabaseNamespace.DatabaseName); }
    }
}
