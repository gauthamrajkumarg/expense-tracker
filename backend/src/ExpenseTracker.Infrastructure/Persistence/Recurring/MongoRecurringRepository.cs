using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Recurring;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Recurring;
using ExpenseTracker.Domain.Transactions;
using ExpenseTracker.Infrastructure.Persistence.Ledger;
using MongoDB.Driver;

namespace ExpenseTracker.Infrastructure.Persistence.Recurring;

public sealed class MongoRecurringRepository(IMongoDatabase database, LedgerIndexes indexes) : IRecurringRepository
{
    private readonly IMongoCollection<TransactionDocument> transactions = database.GetCollection<TransactionDocument>("transactions");
    private readonly IMongoCollection<RecurringDecisionDocument> decisions = database.GetCollection<RecurringDecisionDocument>("recurringDecisions");

    public async Task<IReadOnlyList<FinancialTransaction>> ListExpenseTransactionsAsync(UserIdentity owner, int max, CancellationToken ct)
    {
        await indexes.EnsureAsync(ct);
        var filter = MongoTransactionRepository.OwnerFilter(owner) &
            Builders<TransactionDocument>.Filter.Eq(x => x.IsDeleted, false) &
            Builders<TransactionDocument>.Filter.Eq(x => x.TransactionType, "expense");
        var rows = await transactions.Find(filter, new FindOptions { Collation = Collation.Simple })
            .SortBy(x => x.OccurredOn).ThenBy(x => x.Id).Limit(max).ToListAsync(ct);
        return rows.Select(x => x.ToDomain()).ToArray();
    }

    public async Task<IReadOnlyList<RecurringDecision>> ListDecisionsAsync(UserIdentity owner, CancellationToken ct)
    {
        await indexes.EnsureAsync(ct);
        var rows = await decisions.Find(OwnerFilter(owner), new FindOptions { Collation = Collation.Simple }).ToListAsync(ct);
        return rows.Select(x => x.ToDomain()).ToArray();
    }
    public async Task<RecurringDecision?> FindDecisionAsync(UserIdentity owner, string fingerprint, CancellationToken ct)
    {
        await indexes.EnsureAsync(ct);
        var row = await decisions.Find(OwnerFilter(owner) & Builders<RecurringDecisionDocument>.Filter.Eq(x => x.Fingerprint, fingerprint),
            new FindOptions { Collation = Collation.Simple }).FirstOrDefaultAsync(ct);
        return row?.ToDomain();
    }
    public async Task CreateDecisionAsync(UserIdentity owner, RecurringDecision decision, CancellationToken ct)
    {
        EnsureOwner(owner, decision); await indexes.EnsureAsync(ct);
        try { await decisions.InsertOneAsync(RecurringDecisionDocument.FromDomain(decision), cancellationToken: ct); }
        catch (MongoWriteException error) when (error.WriteError.Category == ServerErrorCategory.DuplicateKey)
        { throw new LedgerConflictException("The recurring decision changed. Reload and retry."); }
    }
    public async Task<bool> TryReplaceDecisionAsync(UserIdentity owner, RecurringDecision decision, long expectedVersion, CancellationToken ct)
    {
        EnsureOwner(owner, decision); await indexes.EnsureAsync(ct);
        var filter = OwnerFilter(owner) & Builders<RecurringDecisionDocument>.Filter.Eq(x => x.Fingerprint, decision.Fingerprint) &
            Builders<RecurringDecisionDocument>.Filter.Eq(x => x.Version, expectedVersion);
        var result = await decisions.ReplaceOneAsync(filter, RecurringDecisionDocument.FromDomain(decision),
            new ReplaceOptions { Collation = Collation.Simple }, ct);
        return result.MatchedCount == 1;
    }

    internal static FilterDefinition<RecurringDecisionDocument> OwnerFilter(UserIdentity owner) =>
        Builders<RecurringDecisionDocument>.Filter.Eq("owner.issuer", owner.Issuer) &
        Builders<RecurringDecisionDocument>.Filter.Eq("owner.subject", owner.Subject);
    private static void EnsureOwner(UserIdentity owner, RecurringDecision value)
    { if (value.OwnerKey != OwnerKey.Create(owner.Issuer, owner.Subject)) throw new InvalidOperationException("Decision owner mismatch."); }
}
