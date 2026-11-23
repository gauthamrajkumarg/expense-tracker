using ExpenseTracker.Application.Categories;
using MongoDB.Bson;
using MongoDB.Driver;
using ExpenseTracker.Infrastructure.Persistence.Organization;
using ExpenseTracker.Infrastructure.Persistence.Recurring;

namespace ExpenseTracker.Infrastructure.Persistence.Ledger;

// Lazily initialize on the first repository operation. Contract generation and tests
// can compose the API without requiring a live Mongo server.
public sealed class LedgerIndexes(IMongoDatabase database)
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private bool initialized;

    public async Task EnsureAsync(CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            if (initialized) return;
            await ExpenseTracker.Infrastructure.Persistence.Imports.ImportIndexes.EnsureAsync(database, cancellationToken);
            var accounts = database.GetCollection<FinancialAccountDocument>("financialAccounts");
            var categories = database.GetCollection<CategoryDocument>("categories");
            await accounts.Indexes.CreateManyAsync(AccountIndexes(), cancellationToken);
            await categories.Indexes.CreateManyAsync(CategoryIndexes(), cancellationToken);
            await database.GetCollection<TransactionDocument>("transactions").Indexes.CreateManyAsync(TransactionIndexes(), cancellationToken);
            await database.GetCollection<CategorizationRuleDocument>("categorizationRules").Indexes
                .CreateOneAsync(CategorizationRuleIndex(), cancellationToken: cancellationToken);
            await database.GetCollection<RecurringDecisionDocument>("recurringDecisions").Indexes
                .CreateOneAsync(RecurringDecisionIndex(), cancellationToken: cancellationToken);
            await database.GetCollection<TransactionCreateReceiptDocument>("transactionCreateReceipts").Indexes.CreateOneAsync(ReceiptIndex(), cancellationToken: cancellationToken);
            await database.GetCollection<ExchangeRateCacheDocument>("exchangeRateCache").Indexes.CreateOneAsync(ExchangeRateIndex(), cancellationToken: cancellationToken);
            await database.GetCollection<TransactionNormalizationDocument>("transactionNormalizations").Indexes.CreateManyAsync(NormalizationIndexes(), cancellationToken);
            await database.GetCollection<NormalizationOperationDocument>("normalizationOperations").Indexes.CreateOneAsync(new CreateIndexModel<NormalizationOperationDocument>(
                Builders<NormalizationOperationDocument>.IndexKeys.Ascending("owner.issuer").Ascending("owner.subject").Ascending(x => x.OperationId),
                new CreateIndexOptions { Name = "normalization_owner_operation", Unique = true, Collation = Collation.Simple }), cancellationToken: cancellationToken);
            await database.GetCollection<NormalizationContinuationDocument>("normalizationContinuations").Indexes.CreateOneAsync(new CreateIndexModel<NormalizationContinuationDocument>(
                Builders<NormalizationContinuationDocument>.IndexKeys.Ascending("owner.issuer").Ascending("owner.subject").Ascending(x => x.OperationId).Ascending(x => x.Position),
                new CreateIndexOptions { Name = "normalization_owner_operation_position", Unique = true, Collation = Collation.Simple }), cancellationToken: cancellationToken);
            await database.GetCollection<DemoSeedMarkerDocument>("demoSeedMarkers").Indexes.CreateOneAsync(new CreateIndexModel<DemoSeedMarkerDocument>(
                Builders<DemoSeedMarkerDocument>.IndexKeys.Ascending("owner.issuer").Ascending("owner.subject").Ascending(x => x.DataSetVersion),
                new CreateIndexOptions { Name = "demo_seed_owner_dataset", Unique = true, Collation = Collation.Simple }), cancellationToken: cancellationToken);
            foreach (var category in SystemCategories.All)
            {
                var document = CategoryDocument.FromDomain(category);
                var filter = Builders<CategoryDocument>.Filter.Eq(c => c.Id, document.Id)
                    & Builders<CategoryDocument>.Filter.Eq(c => c.Owner, null);
                var insert = Builders<CategoryDocument>.Update
                    .SetOnInsert(c => c.Owner, null)
                    .SetOnInsert(c => c.Name, document.Name)
                    .SetOnInsert(c => c.NormalizedName, document.NormalizedName)
                    .SetOnInsert(c => c.TransactionType, document.TransactionType)
                    .SetOnInsert(c => c.Icon, document.Icon)
                    .SetOnInsert(c => c.ColorToken, document.ColorToken)
                    .SetOnInsert(c => c.Status, document.Status)
                    .SetOnInsert(c => c.CreatedAt, document.CreatedAt)
                    .SetOnInsert(c => c.UpdatedAt, document.UpdatedAt)
                    .SetOnInsert(c => c.Version, document.Version);
                try
                {
                    await categories.UpdateOneAsync(filter, insert,
                        new UpdateOptions { IsUpsert = true, Collation = Collation.Simple }, cancellationToken);
                }
                catch (MongoWriteException error) when (error.WriteError.Category == ServerErrorCategory.DuplicateKey)
                {
                    // A second API instance may seed concurrently; accept only the same system ID.
                    var existing = await categories.Find(filter, new FindOptions { Collation = Collation.Simple })
                        .FirstOrDefaultAsync(cancellationToken);
                    if (existing is null) throw;
                }
            }
            initialized = true;
        }
        finally { gate.Release(); }
    }

    internal static CreateIndexModel<FinancialAccountDocument>[] AccountIndexes()
    {
        var keys = Builders<FinancialAccountDocument>.IndexKeys.Ascending("owner.issuer").Ascending("owner.subject");
        return
        [
            new(keys.Ascending(c => c.NormalizedName), new CreateIndexOptions<FinancialAccountDocument>
            {
                Name = "account_owner_active_name", Unique = true, Collation = Collation.Simple,
                PartialFilterExpression = Builders<FinancialAccountDocument>.Filter.Eq(c => c.Status, "active")
            }),
            new(keys.Ascending(c => c.Status).Ascending(c => c.NormalizedName), new CreateIndexOptions { Name = "account_owner_status_name", Collation = Collation.Simple })
        ];
    }

    internal static CreateIndexModel<CategoryDocument>[] CategoryIndexes()
    {
        var keys = Builders<CategoryDocument>.IndexKeys.Ascending("owner.issuer").Ascending("owner.subject").Ascending(c => c.TransactionType);
        return
        [
            new(keys.Ascending(c => c.NormalizedName), new CreateIndexOptions<CategoryDocument>
            {
                Name = "category_owner_type_active_name", Unique = true, Collation = Collation.Simple,
                PartialFilterExpression = Builders<CategoryDocument>.Filter.Eq(c => c.Status, "active")
            }),
            new(keys.Ascending(c => c.Status).Ascending(c => c.NormalizedName), new CreateIndexOptions { Name = "category_owner_type_status_name", Collation = Collation.Simple })
        ];
    }

    internal static CreateIndexModel<TransactionCreateReceiptDocument> ReceiptIndex() => new(
        Builders<TransactionCreateReceiptDocument>.IndexKeys.Ascending("owner.issuer").Ascending("owner.subject").Ascending(r => r.OperationId),
        new CreateIndexOptions { Name = "transaction_create_owner_operation", Unique = true, Collation = Collation.Simple });

    internal static CreateIndexModel<ExchangeRateCacheDocument> ExchangeRateIndex() => new(
        Builders<ExchangeRateCacheDocument>.IndexKeys.Ascending(x => x.Provider).Ascending(x => x.DataSetVersion)
            .Ascending(x => x.SourceCurrency).Ascending(x => x.TargetCurrency).Ascending(x => x.EffectiveDate),
        new CreateIndexOptions { Name = "exchange_rate_provider_version_pair_date", Unique = true, Collation = Collation.Simple });

    internal static CreateIndexModel<TransactionNormalizationDocument>[] NormalizationIndexes()
    {
        var keys = Builders<TransactionNormalizationDocument>.IndexKeys.Ascending("owner.issuer").Ascending("owner.subject");
        return
        [
            new(keys.Ascending(x => x.OperationId).Ascending(x => x.TransactionId).Ascending(x => x.TransactionVersion).Ascending(x => x.TargetCurrency),
                new CreateIndexOptions { Name = "normalization_owner_operation_transaction_version_target", Unique = true, Collation = Collation.Simple }),
            new(keys.Ascending(x => x.TransactionId).Ascending(x => x.TransactionVersion).Descending(x => x.CreatedAt).Descending(x => x.Id),
                new CreateIndexOptions { Name = "normalization_owner_transaction_version_current", Collation = Collation.Simple })
        ];
    }

    internal static CreateIndexModel<TransactionDocument>[] TransactionIndexes()
    {
        var keys = Builders<TransactionDocument>.IndexKeys.Ascending("owner.issuer").Ascending("owner.subject");
        return
        [
            new(keys.Ascending(t => t.IsDeleted).Descending(t => t.OccurredOn).Descending(t => t.Id), new CreateIndexOptions { Name = "transaction_owner_live_date_id", Collation = Collation.Simple }),
            new(keys.Ascending(t => t.CategoryId).Descending(t => t.OccurredOn), new CreateIndexOptions { Name = "transaction_owner_category_date", Collation = Collation.Simple }),
            new(keys.Ascending(t => t.NormalizedMerchant).Descending(t => t.OccurredOn).Descending(t => t.Id), new CreateIndexOptions { Name = "transaction_owner_merchant_date_id", Collation = Collation.Simple }),
            new(keys.Ascending(t => t.AccountId).Ascending(t => t.IsDeleted).Descending(t => t.OccurredOn).Descending(t => t.Id), new CreateIndexOptions { Name = "transaction_owner_account_live_date_id", Collation = Collation.Simple })
        ];
    }

    internal static CreateIndexModel<CategorizationRuleDocument> CategorizationRuleIndex() => new(
        Builders<CategorizationRuleDocument>.IndexKeys.Ascending("owner.issuer").Ascending("owner.subject")
            .Ascending(x => x.Priority).Ascending(x => x.Name),
        new CreateIndexOptions { Name = "categorization_rule_owner_priority_name", Unique = true, Collation = Collation.Simple });

    internal static CreateIndexModel<RecurringDecisionDocument> RecurringDecisionIndex() => new(
        Builders<RecurringDecisionDocument>.IndexKeys.Ascending("owner.issuer").Ascending("owner.subject")
            .Ascending(x => x.Fingerprint),
        new CreateIndexOptions { Name = "recurring_decision_owner_fingerprint", Unique = true, Collation = Collation.Simple });
}
