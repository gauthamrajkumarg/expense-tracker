using Xunit.Abstractions;
using System.Text.Json;
using MongoDB.Driver.Core.Events;
using ExpenseTracker.Application.Ledger;
using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Imports;
using ExpenseTracker.Application.Categories;
using ExpenseTracker.Application.Accounts;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Imports;
using ExpenseTracker.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using Xunit;

namespace ExpenseTracker.IntegrationTests;

public sealed class ImportJobsMongoTests(ITestOutputHelper output)
{
    private static readonly UserIdentity Owner = new("issuer", "owner");
    [LiveLedgerFact]
    public async Task Confirmation_is_atomic_replayable_exact_owner_scoped_and_one_job_per_draft()
    {
        await using var f = await Fixture.Create();
        var draft = await f.Prepare(Owner);
        Assert.Equal(0, await f.Count("transactions")); Assert.Equal(0, await f.Count("importJobs"));
        var command = new ConfirmImportCommand(Guid.NewGuid(), 2);
        using var scope = f.Services.CreateScope(); var jobs = scope.ServiceProvider.GetRequiredService<ImportJobService>();
        var job = await jobs.ConfirmAsync(Owner, draft.Id, command, default);
        Assert.Equal(job.Id, (await jobs.ConfirmAsync(Owner, draft.Id, command, default)).Id);
        await Assert.ThrowsAsync<LedgerConflictException>(() => jobs.ConfirmAsync(Owner, draft.Id, command with { ExpectedVersion = 3 }, default));
        await Assert.ThrowsAsync<LedgerConflictException>(() => jobs.ConfirmAsync(Owner, draft.Id, command with { OperationId = Guid.NewGuid() }, default));
        foreach (var foreign in new[] { new UserIdentity("Issuer", "owner"), new UserIdentity("issuer", "Owner") })
            await Assert.ThrowsAsync<LedgerNotFoundException>(() => jobs.GetAsync(foreign, job.Id, default));
        Assert.Equal(1, await f.Count("importJobs")); Assert.Equal(0, await f.Count("importUploads"));
        Assert.Equal(0, await f.Count("importPreviewRows")); Assert.Equal(2, await f.Count("importJobRows"));
        Assert.Equal(2, job.Total); Assert.Equal(2, job.Pending);
    }
    [LiveLedgerFact]
    public async Task Leased_turn_survives_repository_restart_and_preserves_receipts_claims_and_counts()
    {
        await using var f = await Fixture.Create(); var draft = await f.Prepare(Owner);
        Guid jobId; ImportJobLease lease;
        using (var scope = f.Services.CreateScope())
        {
            jobId = (await scope.ServiceProvider.GetRequiredService<ImportJobService>().ConfirmAsync(Owner, draft.Id, new(Guid.NewGuid(), 2), default)).Id;
            lease = (await scope.ServiceProvider.GetRequiredService<IImportJobRepository>().TryClaimNextAsync(Guid.NewGuid(), default))!;
            await scope.ServiceProvider.GetRequiredService<IImportRowCommitter>().CommitAsync(lease, 1, default);
        }
        using (var scope = f.Services.CreateScope())
        {
            var repository = scope.ServiceProvider.GetRequiredService<IImportJobRepository>();
            Assert.Null(await repository.TryClaimNextAsync(Guid.NewGuid(), default));
            await f.Database.GetCollection<BsonDocument>("importJobs").UpdateOneAsync(new BsonDocument("_id", jobId.ToString("D")), Builders<BsonDocument>.Update.Set("leaseExpiresAt", DateTime.UtcNow.AddMinutes(-2)));
            var recovered = (await repository.TryClaimNextAsync(Guid.NewGuid(), default))!;
            Assert.NotEqual(lease.FencingToken, recovered.FencingToken);
            Assert.Null(await repository.RenewAsync(lease, default));
            await Assert.ThrowsAsync<LedgerConflictException>(() => scope.ServiceProvider.GetRequiredService<IImportRowCommitter>().CommitAsync(lease, 2, default));
            await scope.ServiceProvider.GetRequiredService<ImportJobRunner>().RunTurnAsync(recovered, default);
            var job = await scope.ServiceProvider.GetRequiredService<ImportJobService>().GetAsync(Owner, jobId, default);
            Assert.Equal(ImportJobState.Completed, job.State); Assert.Equal(2, job.Accepted); Assert.Equal(0, job.Pending);
            Assert.Equal(job.Total, job.Pending + job.Accepted + job.Duplicate + job.Rejected); Assert.True(job.CorrectedAccepted <= job.Accepted);
            Assert.Equal(2, await f.Count("transactions")); Assert.Equal(2, await f.Count("transactionCreateReceipts")); Assert.Equal(2, await f.Count("importClaims"));
            Assert.Equal(0, await f.Count("importJobRows"));
        }
    }
    [LiveLedgerFact]
    public async Task Concurrent_confirmation_quota_is_atomic_across_fresh_scopes_and_exact_case_owners()
    {
        await using var f = await Fixture.Create(); var first = await f.Prepare(Owner); var second = await f.Prepare(Owner);
        async Task<ImportJobView?> Confirm(ImportDraftView draft)
        {
            using var scope = f.Services.CreateScope();
            try { return await scope.ServiceProvider.GetRequiredService<ImportJobService>().ConfirmAsync(Owner, draft.Id, new(Guid.NewGuid(), 2), default); }
            catch (LedgerConflictException) { return null; }
        }
        var results = await Task.WhenAll(Confirm(first), Confirm(second)); Assert.Single(results, x => x is not null);
        Assert.Equal(1, await f.Count("importJobs")); Assert.Equal(1, await f.Count("importUploads"));
        var other = new UserIdentity("issuer", "Owner"); var foreign = await f.Prepare(other);
        using var scope = f.Services.CreateScope();
        Assert.Equal(ImportJobState.Pending, (await scope.ServiceProvider.GetRequiredService<ImportJobService>().ConfirmAsync(other, foreign.Id, new(Guid.NewGuid(), 2), default)).State);
    }
    [LiveLedgerFact]
    public async Task Explicit_retry_preserves_job_and_row_operations_and_enforces_three_payload_quota()
    {
        await using var f = await Fixture.Create(); var jobsCreated = new List<Guid>();
        for (var i = 0; i < 3; i++)
        {
            var draft = await f.Prepare(Owner); using var scope = f.Services.CreateScope(); var services = scope.ServiceProvider;
            var job = await services.GetRequiredService<ImportJobService>().ConfirmAsync(Owner, draft.Id, new(Guid.NewGuid(), 2), default);
            jobsCreated.Add(job.Id); var repository = services.GetRequiredService<IImportJobRepository>();
            var lease = (await repository.TryClaimNextAsync(Guid.NewGuid(), default))!;
            if (i == 0) await services.GetRequiredService<IImportRowCommitter>().CommitAsync(lease, 1, default);
            await repository.FinishTurnAsync(lease, true, default);
        }
        var blocked = await f.Prepare(Owner);
        using (var scope = f.Services.CreateScope())
        {
            var services = scope.ServiceProvider; var jobs = services.GetRequiredService<ImportJobService>();
            await Assert.ThrowsAsync<LedgerConflictException>(() => jobs.ConfirmAsync(Owner, blocked.Id, new(Guid.NewGuid(), 2), default));
            var failed = await jobs.GetAsync(Owner, jobsCreated[0], default); Assert.True(failed.PartialSuccess); Assert.True(failed.Retryable);
            var before = await f.Database.GetCollection<BsonDocument>("importJobRows").Find(new BsonDocument("jobId", failed.Id.ToString("D"))).SingleAsync();
            var retry = new RetryImportCommand(Guid.NewGuid(), failed.Version);
            var requeued = await jobs.RetryAsync(Owner, failed.Id, retry, default);
            Assert.Equal(failed.Id, requeued.Id); Assert.Equal(requeued.Id, (await jobs.RetryAsync(Owner, failed.Id, retry, default)).Id);
            await Assert.ThrowsAsync<LedgerConflictException>(() => jobs.RetryAsync(Owner, failed.Id, retry with { ExpectedVersion = retry.ExpectedVersion + 1 }, default));
            var after = await f.Database.GetCollection<BsonDocument>("importJobRows").Find(new BsonDocument("jobId", failed.Id.ToString("D"))).SingleAsync();
            Assert.Equal(before["payload"], after["payload"]);
            var lease = (await services.GetRequiredService<IImportJobRepository>().TryClaimNextAsync(Guid.NewGuid(), default))!;
            await services.GetRequiredService<ImportJobRunner>().RunTurnAsync(lease, default);
            var done = await jobs.GetAsync(Owner, failed.Id, default); Assert.Equal(2, done.Accepted); Assert.Equal(0, done.Pending);
            var page = await jobs.ListResultsAsync(Owner, failed.Id, null, 1, default); Assert.Single(page.Rows); Assert.NotNull(page.Continuation);
            Assert.Equal(2, Assert.Single((await jobs.ListResultsAsync(Owner, failed.Id, page.Continuation, 1, default)).Rows).RowNumber);
            Assert.Equal(done.Total, done.Accepted + done.Pending + done.Duplicate + done.Rejected);
        }
    }
    [LiveLedgerFact]
    public async Task Cleanup_reconciles_expired_failed_payload_preserving_active_jobs_results_and_claims()
    {
        await using var f = await Fixture.Create(); var draft = await f.Prepare(Owner);
        using var scope = f.Services.CreateScope(); var services = scope.ServiceProvider; var jobs = services.GetRequiredService<ImportJobService>();
        var failed = await jobs.ConfirmAsync(Owner, draft.Id, new(Guid.NewGuid(), 2), default); var repository = services.GetRequiredService<IImportJobRepository>();
        var lease = (await repository.TryClaimNextAsync(Guid.NewGuid(), default))!;
        await services.GetRequiredService<IImportRowCommitter>().CommitAsync(lease, 1, default);
        await repository.FinishTurnAsync(lease, true, default);
        var activeDraft = await f.Prepare(Owner); var active = await jobs.ConfirmAsync(Owner, activeDraft.Id, new(Guid.NewGuid(), 2), default);
        await f.Database.GetCollection<BsonDocument>("importJobs").UpdateManyAsync(FilterDefinition<BsonDocument>.Empty, Builders<BsonDocument>.Update.Set("expiresAt", DateTime.UtcNow.AddDays(-1)));
        var temporary = await f.Prepare(new("issuer", "other"));
        foreach (var collection in new[] { "importUploads", "importPreviewRows" })
            await f.Database.GetCollection<BsonDocument>(collection).UpdateManyAsync(new BsonDocument("owner.subject", "other"), Builders<BsonDocument>.Update.Set("expiresAt", DateTime.UtcNow.AddMinutes(-1)));
        await repository.CleanupExpiredAsync(default);
        Assert.False((await jobs.GetAsync(Owner, failed.Id, default)).Retryable);
        Assert.Equal(2, await f.Count("importJobRows")); Assert.Equal(0, await f.Count("importUploads")); Assert.Equal(0, await f.Count("importPreviewRows"));
        Assert.Equal(1, await f.Count("transactions")); Assert.Equal(1, await f.Count("importClaims")); Assert.Equal(2, await f.Count("importResults"));
        var expired = await jobs.GetAsync(Owner, failed.Id, default); Assert.Equal(0, expired.Pending); Assert.Equal(1, expired.Accepted); Assert.Equal(1, expired.Rejected);
        Assert.Equal("retry_expired", (await jobs.ListResultsAsync(Owner, failed.Id, null, 50, default)).Rows[1].ReasonCode);
        var pending = await jobs.GetAsync(Owner, active.Id, default); Assert.Equal(2, pending.Pending); Assert.Equal(ImportJobState.Pending, pending.State);
    }
    [LiveLedgerFact]
    public async Task Maximum_failed_payload_cleanup_batches_commands_under_roundtrip_latency()
    {
        var probe = new CommandProbe(); await using var f = await Fixture.Create(probe);
        var draft = await f.Prepare(Owner); using var scope = f.Services.CreateScope(); var services = scope.ServiceProvider;
        var jobs = services.GetRequiredService<ImportJobService>(); var repository = services.GetRequiredService<IImportJobRepository>();
        var job = await jobs.ConfirmAsync(Owner, draft.Id, new(Guid.NewGuid(), 2), default);
        var rowCollection = f.Database.GetCollection<BsonDocument>("importJobRows");
        var template = await rowCollection.Find(new BsonDocument("rowNumber", 1)).SingleAsync();
        var row = JsonSerializer.Deserialize<ImportPreparedRow>(template["payload"].AsString)!;
        await rowCollection.InsertManyAsync(Enumerable.Range(3, 4998).Select(number =>
        {
            var operation = Guid.NewGuid(); var prepared = row with { RowNumber = number, OperationId = operation, Command = row.Command with { OperationId = operation } };
            return new BsonDocument { { "owner", template["owner"].DeepClone() }, { "jobId", job.Id.ToString("D") }, { "rowNumber", number }, { "payload", JsonSerializer.Serialize(prepared) } };
        }));
        await f.Database.GetCollection<BsonDocument>("importJobs").UpdateOneAsync(new BsonDocument("_id", job.Id.ToString("D")), Builders<BsonDocument>.Update.Set("total", 5000).Set("pending", 5000));
        var lease = (await repository.TryClaimNextAsync(Guid.NewGuid(), default))!;
        await repository.FinishTurnAsync(lease, true, default);
        await f.Database.GetCollection<BsonDocument>("importJobs").UpdateOneAsync(new BsonDocument("_id", job.Id.ToString("D")), Builders<BsonDocument>.Update.Set("expiresAt", DateTime.UtcNow.AddDays(-1)));
        probe.Enabled = true; bool timedOut = false;
        using (var sweep = new CancellationTokenSource(TimeSpan.FromSeconds(30)))
        {
            try { await repository.CleanupExpiredAsync(sweep.Token); }
            catch (OperationCanceledException) when (sweep.IsCancellationRequested) { timedOut = true; }
        }
        probe.Enabled = false;
        Assert.False(timedOut, $"Maximum payload cleanup exhausted its deadline after {probe.Commands} commands.");
        output.WriteLine($"Maximum cleanup commands={probe.Commands}; injected latency=5ms per command; rows=5000.");
        Assert.InRange(probe.Commands, 1, 40); // Includes 5ms injected delay per actual Mongo command, not a stopwatch-only assertion.
        Assert.Equal(0, await f.Count("importJobRows")); Assert.Equal(5000, await f.Count("importResults"));
        var expired = await jobs.GetAsync(Owner, job.Id, default);
        Assert.Equal(0, expired.Pending); Assert.Equal(5000, expired.Rejected); Assert.False(expired.Retryable);
        Assert.Equal(expired.Total, expired.Pending + expired.Accepted + expired.Duplicate + expired.Rejected);
    }
    [LiveLedgerFact]
    public async Task Retry_eligibility_uses_server_time_when_application_clock_is_ahead()
    {
        var clock = new SkewClock(); await using var f = await Fixture.Create(clock: clock);
        var draft = await f.Prepare(Owner); using var scope = f.Services.CreateScope(); var services = scope.ServiceProvider;
        var jobs = services.GetRequiredService<ImportJobService>(); var repository = services.GetRequiredService<IImportJobRepository>();
        var job = await jobs.ConfirmAsync(Owner, draft.Id, new(Guid.NewGuid(), 2), default);
        var lease = (await repository.TryClaimNextAsync(Guid.NewGuid(), default))!;
        await repository.FinishTurnAsync(lease, true, default);
        clock.Offset = TimeSpan.FromDays(30);
        var failed = await jobs.GetAsync(Owner, job.Id, default);
        Assert.True(failed.Retryable);
        Assert.Equal(ImportJobState.Pending, (await jobs.RetryAsync(Owner, job.Id, new(Guid.NewGuid(), failed.Version), default)).State);
    }
    [LiveLedgerFact]
    public async Task Batched_cleanup_keeps_payload_until_accepted_receipt_and_claim_are_reconciled()
    {
        foreach (var name in new[] { "transactionCreateReceipts", "importClaims" })
        {
            await using var f = await Fixture.Create(); var draft = await f.Prepare(Owner);
            using var scope = f.Services.CreateScope(); var services = scope.ServiceProvider; var repository = services.GetRequiredService<IImportJobRepository>();
            var job = await services.GetRequiredService<ImportJobService>().ConfirmAsync(Owner, draft.Id, new(Guid.NewGuid(), 2), default);
            var lease = (await repository.TryClaimNextAsync(Guid.NewGuid(), default))!;
            await services.GetRequiredService<IImportRowCommitter>().CommitAsync(lease, 1, default);
            await repository.FinishTurnAsync(lease, true, default);
            await f.Database.GetCollection<BsonDocument>("importJobs").UpdateOneAsync(new BsonDocument("_id", job.Id.ToString("D")), Builders<BsonDocument>.Update.Set("expiresAt", DateTime.UtcNow.AddDays(-1)));
            var collection = f.Database.GetCollection<BsonDocument>(name); var saved = await collection.Find(FilterDefinition<BsonDocument>.Empty).SingleAsync();
            var accepted = await f.Database.GetCollection<BsonDocument>("importResults").Find(FilterDefinition<BsonDocument>.Empty).SingleAsync();
            await collection.DeleteOneAsync(new BsonDocument("_id", saved["_id"]));
            await Assert.ThrowsAsync<InvalidOperationException>(() => repository.CleanupExpiredAsync(default));
            Assert.Equal(1, await f.Count("importJobRows")); Assert.Equal(1, await f.Count("importResults"));
            await collection.InsertOneAsync(saved);
            await repository.CleanupExpiredAsync(default);
            Assert.Equal(0, await f.Count("importJobRows")); Assert.Equal(2, await f.Count("importResults"));
            var preserved = await f.Database.GetCollection<BsonDocument>("importResults").Find(new BsonDocument("rowNumber", 1)).SingleAsync();
            Assert.Equal(accepted, preserved); // Includes immutable accepted provenance, operation and transaction link.
        }
    }
    private sealed class SkewClock : TimeProvider
    {
        public TimeSpan Offset { get; set; }
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow + Offset;
    }
    private sealed class CommandProbe
    {
        public bool Enabled { get; set; }
        public int Commands;
        public void Observe(CommandStartedEvent command)
        {
            if (!Enabled || command.DatabaseNamespace.DatabaseName == "admin") return;
            Interlocked.Increment(ref Commands); Thread.Sleep(5);
        }
    }
    private sealed class Fixture(ServiceProvider services, IMongoClient client, IMongoDatabase database) : IAsyncDisposable
    {
        public ServiceProvider Services => services;
        public IMongoDatabase Database => database;
        public static async Task<Fixture> Create(CommandProbe? probe = null, TimeProvider? clock = null)
        {
            var connection = Environment.GetEnvironmentVariable("LEDGER_MONGO_CONNECTION_STRING") ?? "mongodb://127.0.0.1:27038/?replicaSet=rs0";
            var settings = MongoClientSettings.FromConnectionString(connection);
            if (probe is not null) settings.ClusterConfigurator = cluster => cluster.Subscribe<CommandStartedEvent>(probe.Observe);
            var client = new MongoClient(settings); var name = "import_jobs_" + Guid.NewGuid().ToString("N"); var database = client.GetDatabase(name);
            foreach (var collection in new[] { "importJobs", "importJobRows", "importJobOperations", "importOwnerState", "importResults" })
                await database.CreateCollectionAsync(collection, new CreateCollectionOptions { Collation = new Collation("en", strength: CollationStrength.Secondary) });
            var services = new ServiceCollection().AddInfrastructure(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["MongoDb:ConnectionString"] = connection, ["MongoDb:DatabaseName"] = name }).Build()).AddSingleton<IMongoClient>(client).AddSingleton<TimeProvider>(clock ?? TimeProvider.System).BuildServiceProvider();
            return new(services, client, database);
        }
        public async Task<ImportDraftView> Prepare(UserIdentity owner)
        {
            using var scope = Services.CreateScope(); var services = scope.ServiceProvider;
            var account = await services.GetRequiredService<FinancialAccountService>().CreateAsync(owner, new("Wallet " + Guid.NewGuid().ToString("N"), "cash", "THB", "0"), default);
            var source = await services.GetRequiredService<ImportSourceService>().SaveSourceAsync(owner, new(Guid.NewGuid(), account.Id, "Bank"), default);
            var preparation = services.GetRequiredService<IImportPreparationAccess>();
            var draft = await preparation.CreateUploadAsync(owner, new(Guid.NewGuid(), source.Id, account.Id, "synthetic.csv", Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("date,amount\n2026-10-01,-12\n2026-10-02,-13\n"))), default);
            return await preparation.PreviewAsync(owner, draft.Id, new(1, new(0, "yyyy-MM-dd", ImportNumberConvention.InvariantDecimal, ImportAmountMode.SignedPositiveIncome, AmountColumn: 1), SystemCategories.All.First(x => x.Type == "income").Id, SystemCategories.All.First(x => x.Type == "expense").Id), default);
        }
        public Task<long> Count(string collection) => database.GetCollection<BsonDocument>(collection).CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty);
        public async ValueTask DisposeAsync() { await services.DisposeAsync(); await client.DropDatabaseAsync(database.DatabaseNamespace.DatabaseName); }
    }
}
