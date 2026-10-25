using System.Collections.Immutable;
using ExpenseTracker.Application.Accounts;
using ExpenseTracker.Application.Categories;
using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Imports;
using ExpenseTracker.Application.Ledger;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Imports;
using ExpenseTracker.Infrastructure;
using ExpenseTracker.Infrastructure.Persistence.Ledger;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using MongoDB.Driver.Core.Events;
using System.Diagnostics;
using Xunit;

namespace ExpenseTracker.IntegrationTests;

public sealed class ImportPreparationMongoTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static readonly UserIdentity Owner = new("issuer", "owner");
    [LiveLedgerFact]
    public async Task Owned_source_and_profile_queries_override_hostile_collation_and_preserve_source_identity()
    {
        await using var f = await Fixture.Create(); using var scope = f.Services.CreateScope();
        var (account, source) = await f.References(scope.ServiceProvider, Owner);
        var service = scope.ServiceProvider.GetRequiredService<ImportSourceService>();
        var profile = await service.SaveProfileAsync(Owner, source, new(Guid.NewGuid(), "CSV", Mapping), default);
        var updated = await service.SaveProfileAsync(Owner, source, new(profile.Id, "Updated", Mapping with { DateFormat = "dd/MM/yyyy" }, 1), default);
        Assert.Equal(source, updated.SourceId); Assert.Equal(2, updated.Version);
        foreach (var other in new[] { new UserIdentity("Issuer", "owner"), new UserIdentity("issuer", "Owner") })
        {
            await Assert.ThrowsAsync<LedgerNotFoundException>(() => service.SaveProfileAsync(other, source, new(Guid.NewGuid(), "Foreign", Mapping), default));
            var (otherAccount, _) = await f.References(scope.ServiceProvider, other);
            Assert.Single(await service.ListAsync(other, otherAccount, default));
        }
        Assert.Single(await service.ListAsync(Owner, account, default));
        await service.ArchiveSourceAsync(Owner, source, 1, default);
        Assert.Empty(await service.ListAsync(Owner, account, default));
    }
    [LiveLedgerFact]
    public async Task Concurrent_upload_quota_is_serialized_and_cancellation_purges_payload_atomically()
    {
        await using var f = await Fixture.Create(); using var setup = f.Services.CreateScope(); var (account, source) = await f.References(setup.ServiceProvider, Owner);
        async Task<ImportDraftView?> Upload()
        {
            using var scope = f.Services.CreateScope();
            try { return await scope.ServiceProvider.GetRequiredService<IImportPreparationAccess>().CreateUploadAsync(Owner, Command(account, source), default); }
            catch (LedgerConflictException) { return null; }
        }
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Upload()));
        Assert.Equal(3, results.Count(x => x is not null));
        var first = results.First(x => x is not null)!;
        await setup.ServiceProvider.GetRequiredService<IImportPreparationAccess>().CancelDraftAsync(Owner, first.Id, 1, default);
        Assert.Equal(2, await f.Count("importUploads"));
        Assert.Equal(0, await f.Count("transactions"));
    }
    [LiveLedgerFact]
    public async Task Freeze_joins_outer_transaction_and_rollback_restores_raw_bytes_preview_and_version()
    {
        await using var f = await Fixture.Create(); using var scope = f.Services.CreateScope(); var services = scope.ServiceProvider;
        var (account, source) = await f.References(services, Owner);
        var preparation = services.GetRequiredService<IImportPreparationAccess>();
        var draft = await preparation.CreateUploadAsync(Owner, Command(account, source), default);
        var income = SystemCategories.All.First(x => x.Type == "income").Id;
        var expense = SystemCategories.All.First(x => x.Type == "expense").Id;
        await preparation.PreviewAsync(Owner, draft.Id, new(1, Mapping, income, expense), default);
        await Assert.ThrowsAsync<InjectedFailure>(() => services.GetRequiredService<ILedgerWriteCoordinator>().ExecuteAsync<bool>(async ct =>
        { var frozen = await preparation.FreezeAsync(Owner, draft.Id, 2, ct); Assert.NotEqual(Guid.Empty, frozen.Rows[0].OperationId); throw new InjectedFailure(); }, default));
        Assert.Equal(2, (await preparation.GetDraftAsync(Owner, draft.Id, default)).Version);
        Assert.Equal(1, await f.Count("importUploads"));
        var result = await preparation.FreezeAsync(Owner, draft.Id, 2, default);
        Assert.Single(result.Rows); Assert.Equal(0, await f.Count("importUploads"));
        var stored = await f.Database.GetCollection<BsonDocument>("importPreviewRows").Find(FilterDefinition<BsonDocument>.Empty).SingleAsync();
        Assert.False(stored.Contains("expiresAt"));
        await services.GetRequiredService<IImportPreparationRepository>().CleanupExpiredAsync(DateTimeOffset.UtcNow.AddDays(2), default);
        Assert.Equal(1, await f.Count("importPreviewRows")); Assert.Equal(0, await f.Count("transactions"));
    }
    [LiveLedgerFact]
    public async Task Concurrent_corrections_touch_root_version_and_cannot_replace_the_winning_rows()
    {
        await using var f = await Fixture.Create(); using var setup = f.Services.CreateScope(); var (account, source) = await f.References(setup.ServiceProvider, Owner);
        var service = setup.ServiceProvider.GetRequiredService<IImportPreparationAccess>(); var draft = await service.CreateUploadAsync(Owner, Command(account, source), default);
        await service.PreviewAsync(Owner, draft.Id, new(1, Mapping, SystemCategories.All.First(x => x.Type == "income").Id, SystemCategories.All.First(x => x.Type == "expense").Id), default);
        async Task<bool> Correct(decimal amount)
        {
            using var scope = f.Services.CreateScope();
            try { await scope.ServiceProvider.GetRequiredService<IImportPreparationAccess>().CorrectAsync(Owner, draft.Id, new(2, [new(1, new(new(2026, 10, 1), "expense", amount, "THB", null))]), default); return true; }
            catch (LedgerConflictException) { return false; }
        }
        var outcomes = await Task.WhenAll(Correct(15), Correct(20)); Assert.Single(outcomes, x => x);
        Assert.Equal(3, (await service.GetDraftAsync(Owner, draft.Id, default)).Version);
        var row = Assert.Single((await service.ListRowsAsync(Owner, draft.Id, null, 50, default)).Rows);
        Assert.Equal(outcomes[0] ? 15m : 20m, row.Proposal!.Amount); Assert.Equal("-12", row.Original.Amount);
    }
    [LiveLedgerFact]
    public async Task Raw_and_preview_repository_reads_enforce_expiry_before_physical_cleanup()
    {
        await using var f = await Fixture.Create(); using var scope = f.Services.CreateScope(); var services = scope.ServiceProvider;
        var (account, source) = await f.References(services, Owner); var preparation = services.GetRequiredService<IImportPreparationAccess>();
        var draft = await preparation.CreateUploadAsync(Owner, Command(account, source), default);
        await preparation.PreviewAsync(Owner, draft.Id, new(1, Mapping, SystemCategories.All.First(x => x.Type == "income").Id, SystemCategories.All.First(x => x.Type == "expense").Id), default);
        var expiry = Builders<BsonDocument>.Update.Set("expiresAt", DateTime.UtcNow.AddSeconds(-1));
        await f.Database.GetCollection<BsonDocument>("importUploads").UpdateManyAsync(FilterDefinition<BsonDocument>.Empty, expiry);
        await f.Database.GetCollection<BsonDocument>("importPreviewRows").UpdateManyAsync(FilterDefinition<BsonDocument>.Empty, expiry);
        var repository = services.GetRequiredService<IImportPreparationRepository>();
        Assert.Null(await repository.ReadUploadAsync(Owner, draft.Id, default));
        Assert.Empty(await repository.ReadRowsAsync(Owner, draft.Id, default));
        await Assert.ThrowsAsync<ImportDraftExpiredException>(() => preparation.FreezeAsync(Owner, draft.Id, 2, default));
    }
    [LiveLedgerFact]
    public async Task Candidate_reader_and_unique_claim_revision_indexes_scope_exact_owner_account_and_source()
    {
        await using var f = await Fixture.Create(); using var scope = f.Services.CreateScope(); var services = scope.ServiceProvider;
        var (account, source) = await f.References(services, Owner); var transaction = Guid.NewGuid();
        BsonDocument Claim(UserIdentity owner) => new() { { "owner", new BsonDocument { { "issuer", owner.Issuer }, { "subject", owner.Subject } } },
            { "accountId", account.ToString("D") }, { "sourceId", source.ToString("D") }, { "sourceIdentityKey", "source-v1:TEST" }, { "financialFingerprint", "financial-v1:TEST" }, { "transactionId", transaction.ToString("D") } };
        await f.Database.GetCollection<BsonDocument>("importClaims").InsertOneAsync(Claim(Owner));
        await f.Database.GetCollection<BsonDocument>("importClaims").InsertOneAsync(Claim(new("Issuer", "owner")));
        await Assert.ThrowsAsync<MongoWriteException>(() => f.Database.GetCollection<BsonDocument>("importClaims").InsertOneAsync(Claim(Owner)));
        var revision = Claim(Owner); revision.Remove("sourceIdentityKey"); revision.Remove("transactionId"); revision.Add("revision", 9L);
        await f.Database.GetCollection<BsonDocument>("importFingerprintRevisions").InsertOneAsync(revision);
        var reader = services.GetRequiredService<IImportDuplicateReader>();
        var result = (await reader.ReadAsync(Owner, account, source, ["financial-v1:TEST"], default))["financial-v1:TEST"];
        Assert.Equal(9, result.FingerprintRevision); Assert.Equal(transaction, Assert.Single(result.CandidateTransactionIds));
        Assert.Empty((await reader.ReadAsync(new("issuer", "Owner"), account, source, ["financial-v1:TEST"], default))["financial-v1:TEST"].CandidateTransactionIds);
        Assert.Empty((await reader.ReadAsync(Owner, account, Guid.NewGuid(), ["financial-v1:TEST"], default))["financial-v1:TEST"].CandidateTransactionIds);
    }
    [LiveLedgerFact]
    public async Task Repeated_statement_and_external_id_matches_are_certain_duplicates_without_possible_review_and_changed_id_content_conflicts()
    {
        foreach (var externalId in new[] { false, true })
        {
            await using var f = await Fixture.Create(); using var scope = f.Services.CreateScope(); var services = scope.ServiceProvider;
            var (account, source) = await f.References(services, Owner); var preparation = services.GetRequiredService<IImportPreparationAccess>();
            var csv = externalId ? "date,amount,id\n2026-10-01,-12,ID-1\n" : "date,amount\n2026-10-01,-12\n";
            var upload = Command(account, source) with { Base64 = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(csv)) };
            var mapping = new PreviewStatementCommand(1, Mapping with { ExternalIdColumn = externalId ? 2 : null }, SystemCategories.All.First(x => x.Type == "income").Id, SystemCategories.All.First(x => x.Type == "expense").Id);
            var first = await preparation.CreateUploadAsync(Owner, upload, default);
            await preparation.PreviewAsync(Owner, first.Id, mapping, default);
            var approved = Assert.Single((await preparation.FreezeAsync(Owner, first.Id, 2, default)).Rows);
            await f.Database.GetCollection<BsonDocument>("importClaims").InsertOneAsync(new BsonDocument
            { { "owner", new BsonDocument { { "issuer", Owner.Issuer }, { "subject", Owner.Subject } } }, { "accountId", account.ToString("D") },
                { "sourceId", source.ToString("D") }, { "sourceIdentityKey", approved.SourceIdentityKey }, { "financialFingerprint", approved.FinancialFingerprint }, { "transactionId", Guid.NewGuid().ToString("D") } });
            var repeated = await preparation.CreateUploadAsync(Owner, upload with { OperationId = Guid.NewGuid() }, default);
            await preparation.PreviewAsync(Owner, repeated.Id, mapping, default);
            var row = Assert.Single((await preparation.ListRowsAsync(Owner, repeated.Id, null, 50, default)).Rows);
            Assert.Equal("source_duplicate", row.IdentityReview?.Code); Assert.Empty(row.Issues);
            Assert.Equal(ImportDuplicateDecision.Unreviewed, row.DuplicateDecision);
            Assert.Single((await preparation.FreezeAsync(Owner, repeated.Id, 2, default)).Rows);
            if (externalId)
            {
                var changed = await preparation.CreateUploadAsync(Owner, upload with { OperationId = Guid.NewGuid(), Base64 = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(csv.Replace("-12", "-13", StringComparison.Ordinal))) }, default);
                await preparation.PreviewAsync(Owner, changed.Id, mapping, default);
                Assert.Equal("source_identity_conflict", Assert.Single((await preparation.ListRowsAsync(Owner, changed.Id, null, 50, default)).Rows).IdentityReview?.Code);
                await Assert.ThrowsAsync<DomainValidationException>(() => preparation.FreezeAsync(Owner, changed.Id, 2, default));
            }
        }
    }
    [LiveLedgerFact]
    public async Task Maximum_size_confirmation_uses_bounded_category_commands_under_five_second_deadline()
    {
        var categoryCommands = 0; var measuring = false;
        await using var f = await Fixture.Create(command =>
        {
            if (measuring && command.CommandName == "find" && command.Command["find"] == "categories")
            {
                Interlocked.Increment(ref categoryCommands);
                Thread.Sleep(5);
            }
        });
        using var scope = f.Services.CreateScope(); var services = scope.ServiceProvider;
        var (account, source) = await f.References(services, Owner);
        var preparation = services.GetRequiredService<IImportPreparationAccess>();
        var csv = "date,amount\n" + string.Concat(Enumerable.Repeat("2026-10-01,-12\n", 5000));
        var upload = Command(account, source) with { Base64 = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(csv)) };
        var draft = await preparation.CreateUploadAsync(Owner, upload, default);
        await preparation.PreviewAsync(Owner, draft.Id, new(1, Mapping, SystemCategories.All.First(x => x.Type == "income").Id, SystemCategories.All.First(x => x.Type == "expense").Id), default);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        measuring = true; var elapsed = Stopwatch.StartNew();
        var jobs = services.GetRequiredService<ImportJobService>();
        var command = new ConfirmImportCommand(Guid.NewGuid(), 2);
        var job = await jobs.ConfirmAsync(Owner, draft.Id, command, deadline.Token);
        elapsed.Stop(); measuring = false;
        Assert.Equal(5000, job.Total);
        Assert.InRange(categoryCommands, 1, 2);
        Assert.True(elapsed.Elapsed < TimeSpan.FromSeconds(5));
        Assert.Equal(0, await f.Count("importUploads"));
        Assert.Equal(0, await f.Count("importPreviewRows"));
        var durable = await f.Database.GetCollection<BsonDocument>("importJobRows").Find(FilterDefinition<BsonDocument>.Empty).ToListAsync();
        var bytes = durable.Sum(row => (long)row.ToBson().Length);
        Assert.Equal(5000, durable.Count); Assert.InRange(bytes, 1, ImportLimits.MaxPersistedPayloadBytes);
        var approved = durable.Select(document => System.Text.Json.JsonSerializer.Deserialize<ImportPreparedRow>(document["payload"].AsString)!).ToArray();
        Assert.Equal(5000, approved.Select(row => row.OperationId).Distinct().Count());
        Assert.All(approved, row => { Assert.NotEqual(Guid.Empty, row.OperationId); Assert.Equal("-12", row.Original.Amount); });
        Assert.Equal(job.Id, (await jobs.ConfirmAsync(Owner, draft.Id, command, default)).Id);
        output.WriteLine($"5000-row confirmation: {elapsed.ElapsedMilliseconds} ms, {categoryCommands} category find command(s), {bytes} durable job-row bytes.");
    }
    [LiveLedgerFact]
    public async Task Payload_over_eight_mebibytes_rejects_preview_and_approved_rows_without_partial_writes()
    {
        await using var f = await Fixture.Create(); using var scope = f.Services.CreateScope(); var services = scope.ServiceProvider;
        var (account, source) = await f.References(services, Owner);
        var preparation = services.GetRequiredService<IImportPreparationAccess>();
        var csv = "date,amount,note\n" + string.Concat(Enumerable.Repeat("2026-10-01,-12," + new string('n', 380) + "\n", 5000));
        var upload = Command(account, source) with { Base64 = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(csv)) };
        var oversized = await preparation.CreateUploadAsync(Owner, upload, default);
        var previewError = await Assert.ThrowsAsync<DomainValidationException>(() => preparation.PreviewAsync(Owner, oversized.Id,
            new(1, Mapping with { NoteColumn = 2 }, SystemCategories.All.First(x => x.Type == "income").Id, SystemCategories.All.First(x => x.Type == "expense").Id), default));
        Assert.Equal("rows", previewError.Field); Assert.Equal("The import payload limit is exceeded.", previewError.Message);
        Assert.Equal(1, (await preparation.GetDraftAsync(Owner, oversized.Id, default)).Version);
        Assert.Equal(1, await f.Count("importUploads")); Assert.Equal(0, await f.Count("importPreviewRows"));
        var draft = await preparation.CreateUploadAsync(Owner, Command(account, source), default);
        await preparation.PreviewAsync(Owner, draft.Id, new(1, Mapping, SystemCategories.All.First(x => x.Type == "income").Id, SystemCategories.All.First(x => x.Type == "expense").Id), default);
        var approvedError = await Assert.ThrowsAsync<DomainValidationException>(() => services.GetRequiredService<ILedgerWriteCoordinator>().ExecuteAsync(async ct =>
        {
            var frozen = await preparation.FreezeAsync(Owner, draft.Id, 2, ct);
            var row = frozen.Rows[0]; var longNote = new string('n', 1000);
            var oversizedRows = Enumerable.Range(1, 5000).Select(number => row with
            { RowNumber = number, OperationId = Guid.NewGuid(), Command = row.Command with { Note = longNote }, Original = row.Original with { Note = longNote } }).ToImmutableArray();
            return await services.GetRequiredService<IImportJobRepository>().CreateAsync(Owner, frozen with { Rows = oversizedRows }, new(Guid.NewGuid(), 2), ct);
        }, default));
        Assert.Equal("rows", approvedError.Field); Assert.Equal("The import payload limit is exceeded.", approvedError.Message);
        Assert.Equal(2, (await preparation.GetDraftAsync(Owner, draft.Id, default)).Version);
        Assert.Equal(2, await f.Count("importUploads")); Assert.Equal(1, await f.Count("importPreviewRows"));
        Assert.Equal(0, await f.Count("importJobs")); Assert.Equal(0, await f.Count("importJobRows")); Assert.Equal(0, await f.Count("importJobOperations"));
    }
    private sealed class InjectedFailure : Exception;
    private static readonly ImportMapping Mapping = new(0, "yyyy-MM-dd", ImportNumberConvention.InvariantDecimal, ImportAmountMode.SignedPositiveIncome, AmountColumn: 1);
    private static UploadStatementCommand Command(Guid account, Guid source) => new(Guid.NewGuid(), source, account, "test.csv", Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("date,amount\n2026-10-01,-12\n")));
    private sealed class Fixture(ServiceProvider services, IMongoClient client, IMongoDatabase database) : IAsyncDisposable
    {
        public ServiceProvider Services => services;
        public IMongoDatabase Database => database;
        public static async Task<Fixture> Create(Action<CommandStartedEvent>? commandStarted = null)
        {
            var connection = Environment.GetEnvironmentVariable("LEDGER_MONGO_CONNECTION_STRING") ?? "mongodb://127.0.0.1:27038/?replicaSet=rs0";
            var settings = MongoClientSettings.FromConnectionString(connection);
            if (commandStarted is not null) settings.ClusterConfigurator = cluster => cluster.Subscribe(commandStarted);
            var client = new MongoClient(settings); var name = "import_preparation_" + Guid.NewGuid().ToString("N"); var database = client.GetDatabase(name);
            foreach (var collection in new[] { "importSources", "importMappingProfiles", "importDrafts", "importOwnerState", "importUploads", "importPreviewRows", "importClaims", "importFingerprintRevisions" })
                await database.CreateCollectionAsync(collection, new CreateCollectionOptions { Collation = new Collation("en", strength: CollationStrength.Secondary) });
            var services = new ServiceCollection().AddInfrastructure(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["MongoDb:ConnectionString"] = connection, ["MongoDb:DatabaseName"] = name }).Build()).AddSingleton<IMongoClient>(client).BuildServiceProvider();
            return new(services, client, database);
        }
        public async Task<(Guid Account, Guid Source)> References(IServiceProvider services, UserIdentity owner)
        {
            var account = await services.GetRequiredService<FinancialAccountService>().CreateAsync(owner, new("Wallet", "cash", "THB", "0"), default);
            var source = await services.GetRequiredService<ImportSourceService>().SaveSourceAsync(owner, new(Guid.NewGuid(), account.Id, "Bank"), default);
            return (account.Id, source.Id);
        }
        public Task<long> Count(string collection) => database.GetCollection<BsonDocument>(collection).CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty);
        public async ValueTask DisposeAsync() { await services.DisposeAsync(); await client.DropDatabaseAsync(database.DatabaseNamespace.DatabaseName); }
    }
}
