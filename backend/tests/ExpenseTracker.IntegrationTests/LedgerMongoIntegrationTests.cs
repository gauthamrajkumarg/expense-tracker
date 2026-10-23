using ExpenseTracker.Application.Accounts;
using ExpenseTracker.Application.Categories;
using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Ledger;
using ExpenseTracker.Application.Profiles;
using ExpenseTracker.Application.Transactions;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Transactions;
using ExpenseTracker.Infrastructure.Persistence.Ledger;
using ExpenseTracker.Infrastructure.Persistence.Profiles;
using ExpenseTracker.Testing;
using MongoDB.Bson;
using MongoDB.Driver;
using Xunit;

namespace ExpenseTracker.IntegrationTests;

public sealed class LiveLedgerFactAttribute : FactAttribute
{
    public LiveLedgerFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("LEDGER_LIVE_TESTS") != "1")
            Skip = "Set LEDGER_LIVE_TESTS=1 with a transaction-capable Mongo replica set to run live ledger contracts.";
    }
}

public sealed class LedgerMongoIntegrationTests
{
    private static readonly UserIdentity Owner = new("issuer", "owner");
    private static readonly UserIdentity Other = new("issuer-other", "owner");

    [LiveLedgerFact]
    public async Task Concurrent_keyed_creates_and_new_scopes_return_one_immutable_persisted_result()
    {
        await using var fixture = await Fixture.Create(); var scope = fixture.Scope(); var (account, category) = await scope.References();
        var command = Command(account, category);
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => fixture.Scope().Transactions.CreateAsync(Owner, command, default)));
        var original = results[0]; Assert.All(results, item => Assert.Equal(original, item));
        Assert.Equal(1, await fixture.Database.GetCollection<BsonDocument>("transactions").CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty));
        Assert.Equal(1, await fixture.Database.GetCollection<BsonDocument>("transactionCreateReceipts").CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty));
        var changed = await scope.Transactions.UpdateAsync(Owner, original.Id, new(account, category, "expense", "99", new(2026, 10, 7), 1), default);
        await scope.Transactions.DeleteAsync(Owner, changed.Id, 2, default);
        await scope.Accounts.ArchiveAsync(Owner, account, 1, default);
        var restarted = fixture.Scope();
        Assert.Equal(original, await restarted.Transactions.CreateAsync(Owner, command, default));
        await Assert.ThrowsAsync<LedgerConflictException>(() => restarted.Transactions.CreateAsync(Owner, command with { Note = "Changed request" }, default));
        var indexes = await (await fixture.Database.GetCollection<BsonDocument>("transactionCreateReceipts").Indexes.ListAsync()).ToListAsync();
        var unique = indexes.Single(x => x["name"] == "transaction_create_owner_operation");
        Assert.True(unique["unique"].AsBoolean);
        Assert.Equal(new[] { "owner.issuer", "owner.subject", "operationId" }, unique["key"].AsBsonDocument.Names);
    }

    [LiveLedgerFact]
    public async Task Same_operation_with_concurrent_different_payloads_rolls_back_the_losing_transaction()
    {
        await using var fixture = await Fixture.Create(); var scope = fixture.Scope(); var (account, category) = await scope.References();
        var secondAccount = await scope.Accounts.CreateAsync(Owner, new("Other wallet", "cash", "THB", "0"), default);
        var command = Command(account, category);
        async Task<bool> Create(CreateTransactionCommand request)
        {
            try { await fixture.Scope().Transactions.CreateAsync(Owner, request, default); return true; }
            catch (LedgerConflictException) { return false; }
        }
        var outcomes = await Task.WhenAll(Create(command), Create(command with { AccountId = secondAccount.Id }));
        Assert.Single(outcomes, success => success);
        Assert.Equal(1, await fixture.Database.GetCollection<BsonDocument>("transactions").CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty));
        Assert.Equal(1, await fixture.Database.GetCollection<BsonDocument>("transactionCreateReceipts").CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty));
    }

    [LiveLedgerFact]
    public async Task Lost_commit_result_is_reconciled_using_the_committed_receipt_outside_the_write_scope()
    {
        await using var fixture = await Fixture.Create(); var scope = fixture.Scope(); var (account, category) = await scope.References();
        var command = Command(account, category);
        var service = new TransactionService(scope.Repository, scope.AccountRepository, scope.CategoryRepository,
            new LostCommitResultCoordinator(scope.Writes), TimeProvider.System, new UnavailableNormalizationAccess());
        var recovered = await service.CreateAsync(Owner, command, default);
        Assert.Equal(recovered, await fixture.Scope().Transactions.CreateAsync(Owner, command, default));
        Assert.Equal(1, await fixture.Database.GetCollection<BsonDocument>("transactions").CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty));
    }

    [LiveLedgerFact]
    public async Task Receipt_index_race_aborts_the_losing_write_before_reconciliation()
    {
        await using var fixture = await Fixture.Create(); var scope = fixture.Scope(); var (account, _) = await scope.References();
        var secondAccount = await scope.Accounts.CreateAsync(Owner, new("Other wallet", "cash", "THB", "0"), default);
        // Distinct accounts and an immutable shared category avoid any reference-marker conflict;
        // the unique receipt index itself must abort this losing transaction.
        var command = Command(account, SystemCategories.All.First(c => c.Type == "expense").Id);
        var barrier = new BarrierRepository(scope.Repository);
        var losing = scope.TransactionService(barrier).CreateAsync(Owner, command, default);
        await barrier.Reached.Task.WaitAsync(TimeSpan.FromSeconds(15));
        var winner = await fixture.Scope().Transactions.CreateAsync(Owner, command with { AccountId = secondAccount.Id }, default);
        barrier.Release.SetResult();
        await Assert.ThrowsAsync<LedgerConflictException>(() => losing);
        Assert.True(barrier.ReceiptInsertAborted);
        Assert.Equal(winner.Id, Assert.Single((await scope.Queries.ListAsync(Owner, new(), null, 10, default)).Items).Id);
        var unchanged = await fixture.Database.GetCollection<FinancialAccountDocument>("financialAccounts")
            .Find(new BsonDocument("_id", account.ToString("D"))).SingleAsync();
        Assert.Equal(0, unchanged.ReferenceRevision);
    }

    [LiveLedgerFact]
    public async Task Receipt_keys_use_exact_issuer_and_subject_even_with_case_insensitive_database_defaults()
    {
        await using var fixture = await Fixture.Create(); var scope = fixture.Scope();
        // Deliberately use an insensitive collection default; all owner filters/indexes must override it.
        await fixture.Database.CreateCollectionAsync("transactionCreateReceipts", new CreateCollectionOptions { Collation = new Collation("en", strength: CollationStrength.Secondary) });
        var operation = Guid.NewGuid(); var ids = new List<Guid>();
        foreach (var owner in new[] { Owner, Other, new UserIdentity("Issuer", "owner"), new UserIdentity("issuer", "Owner") })
        {
            var account = await scope.Accounts.CreateAsync(owner, new("Wallet", "cash", "THB", "0"), default);
            var category = SystemCategories.All.First(c => c.Type == "expense").Id;
            var command = Command(account.Id, category) with { OperationId = operation };
            var created = await scope.Transactions.CreateAsync(owner, command, default);
            Assert.Equal(created, await fixture.Scope().Transactions.CreateAsync(owner, command, default));
            ids.Add(created.Id);
        }
        Assert.Equal(4, ids.Distinct().Count());
        Assert.Equal(4, await fixture.Database.GetCollection<BsonDocument>("transactionCreateReceipts").CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty));
    }

    private sealed class LostCommitResultCoordinator(ILedgerWriteCoordinator inner) : ILedgerWriteCoordinator
    {
        public async Task<T> ExecuteAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken)
        {
            await inner.ExecuteAsync(operation, cancellationToken);
            var error = new MongoException("The committed result was lost.");
            error.AddErrorLabel("UnknownTransactionCommitResult");
            throw error;
        }
    }

    [LiveLedgerFact]
    public async Task Merchant_search_history_index_and_all_account_summaries_use_real_owned_documents()
    {
        await using var fixture = await Fixture.Create(); var scope = fixture.Scope(); var (account, category) = await scope.References();
        var first = await scope.Transactions.CreateAsync(Owner, Command(account, category) with { Amount = "1.25", Merchant = "Café   North", Note = "Receipt [42]" }, default);
        await scope.Transactions.CreateAsync(Owner, Command(account, category) with { Amount = "2.75", Merchant = "Cafe South", Note = "Second" }, default);
        var systemIncome = SystemCategories.All.First(c => c.Type == "income").Id;
        await scope.Transactions.CreateAsync(Owner, new(Guid.NewGuid(), account, systemIncome, "income", "10", new(2026, 10, 6)), default);
        var systemCategory = await fixture.Database.GetCollection<CategoryDocument>("categories")
            .Find(new BsonDocument("_id", systemIncome.ToString("D"))).SingleAsync();
        Assert.Equal(0, systemCategory.ReferenceRevision);
        Assert.Equal(first.Id, Assert.Single((await scope.Queries.ListAsync(Owner, new(Query: "café north"), null, 1, default)).Items).Id);
        Assert.Equal(first.Id, Assert.Single((await scope.Queries.ListAsync(Owner, new(Query: "[42]"), null, 1, default)).Items).Id);
        Assert.Empty((await scope.Queries.ListAsync(Owner, new(Query: ".*"), null, 10, default)).Items);
        Assert.Empty((await scope.Queries.ListAsync(Other, new(Query: "café"), null, 10, default)).Items);
        var query = new LedgerSummaryQueries(scope.Repository, scope.AccountRepository, scope.Writes);
        var totals = Assert.Single((await query.GetAsync(Owner, default)).Accounts);
        Assert.Equal("10", totals.Income); Assert.Equal("4", totals.Expense); Assert.Equal("6", totals.Available);
        Assert.Empty((await query.GetAsync(Other, default)).Accounts);
        var raw = await fixture.Database.GetCollection<BsonDocument>("transactions").Find(new BsonDocument("_id", first.Id.ToString("D"))).SingleAsync();
        Assert.Equal("CAFÉ NORTH", raw["normalizedMerchant"].AsString); Assert.Equal("Receipt [42]", raw["note"].AsString);
        var definitions = await (await fixture.Database.GetCollection<BsonDocument>("transactions").Indexes.ListAsync()).ToListAsync();
        Assert.Equal(new[] { "owner.issuer", "owner.subject", "normalizedMerchant", "occurredOn", "_id" }, definitions.Single(x => x["name"] == "transaction_owner_merchant_date_id")["key"].AsBsonDocument.Names);
        await scope.Accounts.ArchiveAsync(Owner, account, 1, default);
        Assert.Equal("archived", Assert.Single((await query.GetAsync(Owner, default)).Accounts).Status);
        Assert.Equal("Café   North", (await scope.Transactions.GetAsync(Owner, first.Id, default)).Merchant);
        await Assert.ThrowsAsync<DomainValidationException>(() => scope.Transactions.CreateAsync(Owner, Command(account, category), default));
    }

    [LiveLedgerFact]
    public async Task Summary_preserves_directional_totals_beyond_dotnet_decimal_range()
    {
        await using var fixture = await Fixture.Create();
        var scope = fixture.Scope();
        var (account, _) = await scope.References();
        var income = SystemCategories.All.First(category => category.Type == "income").Id;
        const string maximum = "79228162514264337593543950335";
        await scope.Transactions.CreateAsync(Owner, new(Guid.NewGuid(), account, income, "income", maximum, new(2026, 10, 13)), default);
        await scope.Transactions.CreateAsync(Owner, new(Guid.NewGuid(), account, income, "income", maximum, new(2026, 10, 13)), default);
        await scope.Transactions.CreateAsync(Owner, new(Guid.NewGuid(), account, income, "income", "0.0000000000000000000000000001", new(2026, 10, 13)), default);

        var summary = Assert.Single((await new LedgerSummaryQueries(scope.Repository, scope.AccountRepository, scope.Writes)
            .GetAsync(Owner, default)).Accounts);

        Assert.Equal("158456325028528675187087900670.0000000000000000000000000001", summary.Income);
        Assert.Equal(summary.Income, summary.Available);
    }

    [LiveLedgerFact]
    public async Task Decimal_indexes_owner_queries_cursor_history_and_soft_delete_match_real_server()
    {
        await using var fixture = await Fixture.Create(); var scope = fixture.Scope();
        var (account, category) = await scope.References();
        var first = await scope.Transactions.CreateAsync(Owner, Command(account, category), default);
        var second = await scope.Transactions.CreateAsync(Owner, Command(account, category), default);
        var older = await scope.Transactions.CreateAsync(Owner, Command(account, category) with { OccurredOn = new(2026, 10, 5) }, default);
        var raw = await fixture.Database.GetCollection<BsonDocument>("transactions").Find(new BsonDocument("_id", first.Id.ToString("D"))).SingleAsync();
        Assert.Equal(BsonType.Decimal128, raw["amount"].BsonType); Assert.Equal("2026-10-06", raw["occurredOn"].AsString);
        Assert.Equal(12.3400000000000000001m, Decimal128.ToDecimal(raw["amount"].AsDecimal128));
        Assert.Null(await scope.Repository.FindAsync(Other, first.Id, default));
        Assert.Empty((await scope.Queries.ListAsync(Other, new(AccountId: account), null, 10, default)).Items);
        var page1 = await scope.Queries.ListAsync(Owner, new(), null, 1, default);
        var page2 = await scope.Queries.ListAsync(Owner, new(), TransactionCursor.Decode(page1.NextCursor!), 1, default);
        Assert.Equal(new[] { first.Id, second.Id }.OrderByDescending(id => id.ToString("D"), StringComparer.Ordinal), new[] { page1.Items[0].Id, page2.Items[0].Id });
        var page3 = await scope.Queries.ListAsync(Owner, new(), TransactionCursor.Decode(page2.NextCursor!), 1, default);
        Assert.Equal(older.Id, page3.Items[0].Id); Assert.Null(page3.NextCursor);
        await scope.Transactions.DeleteAsync(Owner, first.Id, 1, default);
        Assert.Null(await scope.Repository.FindAsync(Owner, first.Id, default));
        Assert.Equal(2, (await scope.Queries.ListAsync(Owner, new(), null, 10, default)).Items.Count);
        Assert.True(await scope.Repository.IsReferencedAsync(Owner, category, default));
        await scope.Transactions.DeleteAsync(Owner, second.Id, 1, default); await scope.Transactions.DeleteAsync(Owner, older.Id, 1, default);
        await Assert.ThrowsAsync<LedgerConflictException>(() => scope.Categories.UpdateAsync(Owner, category, new("Food", "income", 1), default));
        await Assert.ThrowsAsync<LedgerConflictException>(() => scope.Accounts.CreateAsync(Owner, new("Wallet", "cash", "THB", "0"), default));
        var otherAccount = await scope.Accounts.CreateAsync(Other, new("Wallet", "cash", "THB", "0"), default); Assert.NotEqual(account, otherAccount.Id);
        var indexes = await fixture.Database.GetCollection<BsonDocument>("transactions").Indexes.ListAsync();
        var definitions = await indexes.ToListAsync();
        var ordering = definitions.Single(x => x["name"] == "transaction_owner_live_date_id")["key"].AsBsonDocument;
        Assert.Equal(new[] { "owner.issuer", "owner.subject", "isDeleted", "occurredOn", "_id" }, ordering.Names);
        var profiles = new UserProfileService(new MongoUserProfileRepository(fixture.Database), TimeProvider.System);
        var concurrentProfiles = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => profiles.GetOrCreateAsync(Owner, default)));
        Assert.Single(concurrentProfiles.Select(p => p.Id).Distinct());
        Assert.Equal(1, await fixture.Database.GetCollection<BsonDocument>("userProfiles").CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty));
    }

    [LiveLedgerFact]
    public async Task Archive_winning_after_snapshot_read_prevents_create()
    {
        await using var fixture = await Fixture.Create(); var scope = fixture.Scope(); var (account, category) = await scope.References();
        var barrier = new BarrierRepository(scope.Repository); var service = scope.TransactionService(barrier);
        var create = service.CreateAsync(Owner, Command(account, category), default);
        await barrier.Reached.Task.WaitAsync(TimeSpan.FromSeconds(15));
        await fixture.Scope().Accounts.ArchiveAsync(Owner, account, 1, default);
        barrier.Release.SetResult();
        await Assert.ThrowsAsync<DomainValidationException>(() => create);
        Assert.Empty((await scope.Queries.ListAsync(Owner, new(), null, 10, default)).Items);
    }

    [LiveLedgerFact]
    public async Task Category_type_winning_after_snapshot_read_prevents_update()
    {
        await using var fixture = await Fixture.Create(); var scope = fixture.Scope(); var (account, category) = await scope.References();
        var initial = await scope.Transactions.CreateAsync(Owner, Command(account, category), default);
        var unused = await scope.Categories.CreateAsync(Owner, new("Unused", "expense"), default);
        var barrier = new BarrierRepository(scope.Repository); var service = scope.TransactionService(barrier);
        var update = service.UpdateAsync(Owner, initial.Id, new(account, unused.Id, "expense", "2", new(2026, 10, 6), 1), default);
        await barrier.Reached.Task.WaitAsync(TimeSpan.FromSeconds(15));
        await fixture.Scope().Categories.UpdateAsync(Owner, unused.Id, new("Unused", "income", 1), default);
        barrier.Release.SetResult();
        await Assert.ThrowsAsync<DomainValidationException>(() => update);
        var unchanged = await scope.Transactions.GetAsync(Owner, initial.Id, default); Assert.Equal(1, unchanged.Version); Assert.Equal(category, unchanged.CategoryId);
    }

    [LiveLedgerFact]
    public async Task Transaction_winning_after_usage_read_prevents_category_type_change()
    {
        await using var fixture = await Fixture.Create(); var scope = fixture.Scope(); var (account, category) = await scope.References();
        var usage = new BarrierUsage(scope.Repository);
        var service = new CategoryService(scope.CategoryRepository, usage, TimeProvider.System, scope.Writes);
        var change = service.UpdateAsync(Owner, category, new("Food", "income", 1), default);
        await usage.Reached.Task.WaitAsync(TimeSpan.FromSeconds(15));
        await fixture.Scope().Transactions.CreateAsync(Owner, Command(account, category), default);
        usage.Release.SetResult();
        await Assert.ThrowsAsync<LedgerConflictException>(() => change);
        Assert.Equal("expense", (await scope.Categories.GetAsync(Owner, category, default)).Type);
    }

    [LiveLedgerFact]
    public async Task Same_version_concurrent_writes_have_one_winner()
    {
        await using var fixture = await Fixture.Create(); var scope = fixture.Scope(); var (account, category) = await scope.References();
        var initial = await scope.Transactions.CreateAsync(Owner, Command(account, category), default);
        async Task<bool> Update(string amount)
        {
            try { await fixture.Scope().Transactions.UpdateAsync(Owner, initial.Id, new(account, category, "expense", amount, new(2026, 10, 6), 1), default); return true; }
            catch (LedgerConflictException) { return false; }
        }
        var results = await Task.WhenAll(Update("2"), Update("3")); Assert.Single(results, x => x);
        Assert.Equal(2, (await scope.Transactions.GetAsync(Owner, initial.Id, default)).Version);
    }

    private static CreateTransactionCommand Command(Guid account, Guid category) => new(Guid.NewGuid(), account, category, "expense", "12.3400000000000000001", new(2026, 10, 6));

    private sealed class Fixture(IMongoClient client, IMongoDatabase database) : IAsyncDisposable
    {
        public IMongoDatabase Database => database;
        public Scope Scope() => new(client, database);
        public static async Task<Fixture> Create()
        {
            var settings = MongoClientSettings.FromConnectionString(Environment.GetEnvironmentVariable("LEDGER_MONGO_CONNECTION_STRING") ?? "mongodb://localhost:27017/?replicaSet=rs0&directConnection=true");
            settings.ServerSelectionTimeout = TimeSpan.FromSeconds(10);
            var client = new MongoClient(settings); var database = client.GetDatabase($"ledger_contract_{Guid.NewGuid():N}");
            var hello = await database.RunCommandAsync<BsonDocument>(new BsonDocument("hello", 1));
            Assert.True(hello.Contains("setName"), "Live ledger tests require a replica set.");
            return new(client, database);
        }
        public ValueTask DisposeAsync() => new(client.DropDatabaseAsync(database.DatabaseNamespace.DatabaseName));
    }

    private sealed class Scope
    {
        public MongoFinancialAccountRepository AccountRepository { get; }
        public MongoCategoryRepository CategoryRepository { get; }
        public MongoTransactionRepository Repository { get; }
        public MongoLedgerWriteCoordinator Writes { get; }
        public FinancialAccountService Accounts { get; }
        public CategoryService Categories { get; }
        public TransactionService Transactions { get; }
        public TransactionQueries Queries { get; }
        public Scope(IMongoClient client, IMongoDatabase database)
        {
            var indexes = new LedgerIndexes(database); var session = new MongoLedgerSession();
            Writes = new(client, indexes, session); AccountRepository = new(database, indexes, session); CategoryRepository = new(database, indexes, session);
            Repository = new(database, indexes, session); Accounts = new(AccountRepository, TimeProvider.System, Writes);
            Categories = new(CategoryRepository, Repository, TimeProvider.System, Writes); Transactions = TransactionService(Repository); Queries = new(Repository, new UnavailableNormalizationAccess());
        }
        public TransactionService TransactionService(ITransactionRepository repository) => new(repository, AccountRepository, CategoryRepository, Writes, TimeProvider.System, new UnavailableNormalizationAccess());
        public async Task<(Guid, Guid)> References()
        {
            var account = await Accounts.CreateAsync(Owner, new("Wallet", "cash", "THB", "0"), default);
            var category = await Categories.CreateAsync(Owner, new("Food", "expense"), default); return (account.Id, category.Id);
        }
    }

    private sealed class BarrierRepository(ITransactionRepository inner) : ITransactionRepository
    {
        public bool ReceiptInsertAborted { get; private set; }
        public TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int calls;
        public Task<TransactionCreateReceipt?> FindCreateReceiptAsync(UserIdentity owner, Guid operationId, CancellationToken ct) => inner.FindCreateReceiptAsync(owner, operationId, ct);
        public async Task SaveCreateReceiptAsync(UserIdentity owner, Guid operationId, TransactionCreateReceipt receipt, CancellationToken ct)
        {
            try { await inner.SaveCreateReceiptAsync(owner, operationId, receipt, ct); }
            catch (MongoException error)
            {
                // MongoDB versions may report a stale-snapshot unique-index race as either
                // duplicate-key or a transient write conflict. Both must abort the ledger insert.
                ReceiptInsertAborted = error.HasErrorLabel("TransientTransactionError") ||
                    error is MongoWriteException write && write.WriteError.Category == ServerErrorCategory.DuplicateKey;
                throw;
            }
        }
        public Task<IReadOnlyList<AccountTransactionTotals>> TotalsAsync(UserIdentity owner, CancellationToken ct) => inner.TotalsAsync(owner, ct);
        private async Task Pause(CancellationToken ct) { if (Interlocked.Increment(ref calls) == 1) { Reached.SetResult(); await Release.Task.WaitAsync(ct); } }
        public Task<FinancialTransaction?> FindAsync(UserIdentity owner, Guid id, CancellationToken ct) => inner.FindAsync(owner, id, ct);
        public Task<IReadOnlyList<FinancialTransaction>> ListAsync(UserIdentity owner, TransactionFilter filter, TransactionCursor? cursor, int limit, CancellationToken ct) => inner.ListAsync(owner, filter, cursor, limit, ct);
        public Task<bool> IsReferencedAsync(UserIdentity owner, Guid id, CancellationToken ct) => inner.IsReferencedAsync(owner, id, ct);
        public async Task CreateAsync(UserIdentity owner, FinancialTransaction transaction, CancellationToken ct) { await Pause(ct); await inner.CreateAsync(owner, transaction, ct); }
        public async Task<bool> TryUpdateAsync(UserIdentity owner, FinancialTransaction transaction, long version,
            bool allowArchivedAccount, bool allowArchivedCategory, CancellationToken ct)
        {
            await Pause(ct);
            return await inner.TryUpdateAsync(owner, transaction, version, allowArchivedAccount, allowArchivedCategory, ct);
        }
    }
    private sealed class BarrierUsage(ICategoryUsage inner) : ICategoryUsage
    {
        public TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int calls;
        public async Task<bool> IsReferencedAsync(UserIdentity owner, Guid category, CancellationToken ct)
        {
            var referenced = await inner.IsReferencedAsync(owner, category, ct);
            if (Interlocked.Increment(ref calls) == 1) { Reached.SetResult(); await Release.Task.WaitAsync(ct); }
            return referenced;
        }
    }
}
