using System.Globalization;
using System.Text.RegularExpressions;
using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Ledger;
using ExpenseTracker.Application.Transactions;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Transactions;
using MongoDB.Driver;
using MongoDB.Bson;

namespace ExpenseTracker.Infrastructure.Persistence.Ledger;

public sealed class MongoTransactionRepository(IMongoDatabase database, LedgerIndexes indexes, MongoLedgerSession session) : ITransactionRepository
{
    private readonly IMongoCollection<TransactionDocument> transactions = database.GetCollection<TransactionDocument>("transactions");

    public async Task<IReadOnlyList<AccountTransactionTotals>> TotalsAsync(UserIdentity owner, CancellationToken cancellationToken)
    {
        await indexes.EnsureAsync(cancellationToken);
        PipelineDefinition<TransactionDocument, BsonDocument> pipeline = new BsonDocument[]
        {
            new("$match", new BsonDocument
            {
                { "owner.issuer", owner.Issuer },
                { "owner.subject", owner.Subject },
                { "isDeleted", false }
            }),
            new("$group", new BsonDocument
            {
                { "_id", new BsonDocument { { "accountId", "$accountId" }, { "currency", "$currency" } } },
                { "income", SumForType("income") },
                { "expense", SumForType("expense") }
            }),
            new("$project", new BsonDocument
            {
                { "accountId", "$_id.accountId" },
                { "currency", "$_id.currency" },
                { "income", new BsonDocument("$toString", "$income") },
                { "expense", new BsonDocument("$toString", "$expense") },
                { "_id", 0 }
            })
        };
        var totals = await transactions.Aggregate(session.Require(), pipeline,
            new AggregateOptions { Collation = Collation.Simple }, cancellationToken).ToListAsync(cancellationToken);
        return totals.Select(total => new AccountTransactionTotals(
            Guid.Parse(total["accountId"].AsString), total["currency"].AsString,
            ExactDecimal.Parse(total["income"].AsString).ToString(),
            ExactDecimal.Parse(total["expense"].AsString).ToString())).ToArray();
    }

    private static BsonDocument SumForType(string transactionType) => new("$sum", new BsonDocument("$cond", new BsonArray
    {
        new BsonDocument("$eq", new BsonArray { "$transactionType", transactionType }), "$amount", 0
    }));

    public async Task<FinancialTransaction?> FindAsync(UserIdentity owner, Guid id, CancellationToken cancellationToken)
    {
        await indexes.EnsureAsync(cancellationToken);
        var document = await transactions.FindLedger(session, LiveFilter(owner) & Builders<TransactionDocument>.Filter.Eq(t => t.Id, id.ToString("D")))
            .FirstOrDefaultAsync(cancellationToken);
        return document?.ToDomain();
    }

    public async Task<IReadOnlyList<FinancialTransaction>> ListAsync(UserIdentity owner, TransactionFilter filter, TransactionCursor? cursor, int limit, CancellationToken cancellationToken)
    {
        if (limit is < 1 or > 101) throw new DomainValidationException("limit", "The page size is invalid.");
        await indexes.EnsureAsync(cancellationToken);
        var documents = await transactions.FindLedger(session, ListFilter(owner, filter, cursor))
            .SortByDescending(t => t.OccurredOn).ThenByDescending(t => t.Id).Limit(limit).ToListAsync(cancellationToken);
        return documents.Select(t => t.ToDomain()).ToArray();
    }

    public async Task<bool> IsReferencedAsync(UserIdentity owner, Guid categoryId, CancellationToken cancellationToken)
    {
        await indexes.EnsureAsync(cancellationToken);
        // Deleted history intentionally participates in category type immutability.
        return await transactions.FindLedger(session, OwnerFilter(owner) & Builders<TransactionDocument>.Filter.Eq(t => t.CategoryId, categoryId.ToString("D")))
            .AnyAsync(cancellationToken);
    }

    public async Task CreateAsync(UserIdentity owner, FinancialTransaction transaction, CancellationToken cancellationToken)
    {
        EnsureOwner(owner, transaction);
        await RevalidateReferences(owner, transaction, cancellationToken);
        try { await transactions.InsertOneAsync(session.Require(), TransactionDocument.FromDomain(transaction), cancellationToken: cancellationToken); }
        catch (MongoWriteException error) when (error.WriteError.Category == ServerErrorCategory.DuplicateKey)
        { throw new LedgerConflictException("The transaction already exists."); }
    }

    public async Task<bool> TryUpdateAsync(UserIdentity owner, FinancialTransaction transaction, long expectedVersion,
        bool allowArchivedAccount, bool allowArchivedCategory, CancellationToken cancellationToken)
    {
        EnsureOwner(owner, transaction);
        if (expectedVersion < 1 || transaction.Version != checked(expectedVersion + 1))
            throw new InvalidOperationException("Transaction version must advance exactly once.");
        if (!transaction.IsDeleted)
            await RevalidateReferences(owner, transaction, cancellationToken, allowArchivedAccount, allowArchivedCategory);
        var result = await transactions.ReplaceOneAsync(session.Require(), UpdateFilter(owner, transaction.Id, expectedVersion),
            TransactionDocument.FromDomain(transaction), new ReplaceOptions { Collation = Collation.Simple }, cancellationToken);
        return result.MatchedCount == 1;
    }

    private async Task RevalidateReferences(UserIdentity owner, FinancialTransaction transaction, CancellationToken ct,
        bool allowArchivedAccount = false, bool allowArchivedCategory = false)
    {
        var accounts = database.GetCollection<FinancialAccountDocument>("financialAccounts");
        var categories = database.GetCollection<CategoryDocument>("categories");
        var accountFilter = MongoFinancialAccountRepository.OwnerFilter(owner) & Builders<FinancialAccountDocument>.Filter.Eq(a => a.Id, transaction.AccountId.ToString("D"));
        var categoryFilter = MongoCategoryRepository.VisibleFilter(owner) & Builders<CategoryDocument>.Filter.Eq(c => c.Id, transaction.CategoryId.ToString("D"));
        var account = await accounts.FindLedger(session, accountFilter).FirstOrDefaultAsync(ct) ?? throw new LedgerNotFoundException();
        var category = await categories.FindLedger(session, categoryFilter).FirstOrDefaultAsync(ct) ?? throw new LedgerNotFoundException();
        if (account.Status != "active" && !allowArchivedAccount)
            throw new DomainValidationException("accountId", "An active owned account is required.");
        if (account.Currency != transaction.Currency.Value) throw new DomainValidationException("currency", "Currency must match the selected account.");
        if ((category.Status != "active" && !allowArchivedCategory) || category.TransactionType != transaction.TransactionType)
            throw new DomainValidationException("categoryId", "An active category of the selected transaction type is required.");
        // Snapshot reads alone permit write skew. Real writes conflict with concurrent archive/type edits,
        // causing the driver's transaction retry to re-read the winning reference state.
        if (account.Status == "active")
            await accounts.UpdateOneAsync(session.Require(), accountFilter, Builders<FinancialAccountDocument>.Update.Inc(a => a.ReferenceRevision, 1),
                new UpdateOptions { Collation = Collation.Simple }, ct);
        // System categories are immutable shared references. Writing their global
        // document would create cross-owner contention without guarding any race.
        if (category.Owner is not null && category.Status == "active")
            await categories.UpdateOneAsync(session.Require(), categoryFilter, Builders<CategoryDocument>.Update.Inc(c => c.ReferenceRevision, 1),
                new UpdateOptions { Collation = Collation.Simple }, ct);
    }

    internal static FilterDefinition<TransactionDocument> OwnerFilter(UserIdentity owner) =>
        Builders<TransactionDocument>.Filter.Eq("owner.issuer", owner.Issuer) & Builders<TransactionDocument>.Filter.Eq("owner.subject", owner.Subject);
    private static FilterDefinition<TransactionDocument> LiveFilter(UserIdentity owner) =>
        OwnerFilter(owner) & Builders<TransactionDocument>.Filter.Eq(t => t.IsDeleted, false);
    internal static FilterDefinition<TransactionDocument> UpdateFilter(UserIdentity owner, Guid id, long version) =>
        LiveFilter(owner) & Builders<TransactionDocument>.Filter.Eq(t => t.Id, id.ToString("D")) & Builders<TransactionDocument>.Filter.Eq(t => t.Version, version);

    internal static FilterDefinition<TransactionDocument> ListFilter(UserIdentity owner, TransactionFilter filter, TransactionCursor? cursor)
    {
        var f = Builders<TransactionDocument>.Filter;
        var result = LiveFilter(owner);
        if (filter.AccountId is { } account) result &= f.Eq(t => t.AccountId, account.ToString("D"));
        if (filter.CategoryId is { } category) result &= f.Eq(t => t.CategoryId, category.ToString("D"));
        if (filter.TransactionType is { } type) result &= f.Eq(t => t.TransactionType, type);
        if (filter.Currency is { } currency) result &= f.Eq(t => t.Currency, currency);
        if (filter.From is { } from) result &= f.Gte(t => t.OccurredOn, from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        if (filter.To is { } to) result &= f.Lte(t => t.OccurredOn, to.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        if (filter.NormalizedMerchant is { } merchant) result &= f.Eq(t => t.NormalizedMerchant, merchant);
        if (TransactionText.Normalize(filter.Query) is { } query)
        {
            var literal = new BsonRegularExpression(Regex.Escape(query));
            // Older records have no normalized note. Keep their notes searchable without
            // interpreting user input as regex or converting notes into merchant history.
            var legacy = new BsonRegularExpression(string.Join(@"\s+", query.Split(' ').Select(Regex.Escape)), "i");
            result &= f.Regex(t => t.NormalizedMerchant, literal) | f.Regex(t => t.NormalizedNote, literal)
                | (f.Eq(t => t.NormalizedNote, null) & f.Regex(t => t.Note, legacy));
        }
        if (cursor is not null)
        {
            var date = cursor.OccurredOn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            result &= f.Lt(t => t.OccurredOn, date) | (f.Eq(t => t.OccurredOn, date) & f.Lt(t => t.Id, cursor.Id.ToString("D")));
        }
        return result;
    }

    private static void EnsureOwner(UserIdentity owner, FinancialTransaction transaction)
    {
        if (transaction.OwnerKey != OwnerKey.Create(owner.Issuer, owner.Subject)) throw new InvalidOperationException("Transaction owner mismatch.");
    }
}
