using ExpenseTracker.Application.DemoData;
using ExpenseTracker.Application.Identity;
using MongoDB.Driver;

namespace ExpenseTracker.Infrastructure.Persistence.Ledger;

public sealed class MongoDemoSeedRepository(IMongoDatabase database, LedgerIndexes indexes, MongoLedgerSession session) : IDemoSeedRepository
{
    private readonly IMongoCollection<DemoSeedMarkerDocument> markers = database.GetCollection<DemoSeedMarkerDocument>("demoSeedMarkers");

    public async Task<DemoSeedState?> FindAsync(UserIdentity owner, string dataSetVersion, CancellationToken ct)
    {
        await indexes.EnsureAsync(ct);
        var collection = session.Current is null ? markers.WithReadPreference(ReadPreference.Primary).WithReadConcern(ReadConcern.Majority) : markers;
        return (await collection.FindLedger(session, MarkerFilter(owner, dataSetVersion)).FirstOrDefaultAsync(ct))?.ToState();
    }

    public async Task<bool> HasOwnedLedgerAsync(UserIdentity owner, CancellationToken ct)
    {
        await indexes.EnsureAsync(ct);
        return await database.GetCollection<FinancialAccountDocument>("financialAccounts").FindLedger(session, OwnerFilter<FinancialAccountDocument>(owner)).AnyAsync(ct)
            || await database.GetCollection<CategoryDocument>("categories").FindLedger(session, OwnerFilter<CategoryDocument>(owner)).AnyAsync(ct)
            || await database.GetCollection<TransactionDocument>("transactions").FindLedger(session, OwnerFilter<TransactionDocument>(owner)).AnyAsync(ct);
    }

    public Task InsertAsync(UserIdentity owner, DemoSeedState state, CancellationToken ct) =>
        markers.InsertOneAsync(session.Require(), new DemoSeedMarkerDocument
        {
            Owner = LedgerOwnerDocument.FromIdentity(owner),
            DataSetVersion = state.DataSetVersion,
            Status = state.Status,
            AccountIds = state.AccountIds.Select(x => x.ToString("D")).ToArray(),
            CategoryIds = state.CategoryIds.Select(x => x.ToString("D")).ToArray(),
            Transactions = state.Transactions.Select(DemoSeedTransactionDocument.FromCommand).ToArray()
        }, cancellationToken: ct);

    public async Task<bool> CanResumeAsync(UserIdentity owner, DemoSeedState state, CancellationToken ct)
    {
        await indexes.EnsureAsync(ct);
        var accounts = await database.GetCollection<FinancialAccountDocument>("financialAccounts").FindLedger(session, OwnerFilter<FinancialAccountDocument>(owner)).ToListAsync(ct);
        if (accounts.Count != state.AccountIds.Length || accounts.Any(x => x.Version != 1 || x.Status != "active" || !state.AccountIds.Contains(Guid.Parse(x.Id)))) return false;
        var categories = await database.GetCollection<CategoryDocument>("categories").FindLedger(session, OwnerFilter<CategoryDocument>(owner)).ToListAsync(ct);
        if (categories.Count != state.CategoryIds.Length || categories.Any(x => x.Version != 1 || x.Status != "active" || !state.CategoryIds.Contains(Guid.Parse(x.Id)))) return false;
        var operations = state.Transactions.Select(x => x.OperationId.ToString("D")).ToArray();
        var receipts = await database.GetCollection<TransactionCreateReceiptDocument>("transactionCreateReceipts")
            .FindLedger(session, OwnerFilter<TransactionCreateReceiptDocument>(owner) & Builders<TransactionCreateReceiptDocument>.Filter.In(x => x.OperationId, operations)).ToListAsync(ct);
        var originals = receipts.Select(x => x.Transaction.Id).ToHashSet(StringComparer.Ordinal);
        var transactions = await database.GetCollection<TransactionDocument>("transactions").FindLedger(session, OwnerFilter<TransactionDocument>(owner)).ToListAsync(ct);
        return transactions.All(x => x.Version == 1 && !x.IsDeleted && originals.Contains(x.Id));
    }

    public async Task FinishAsync(UserIdentity owner, string dataSetVersion, string status, CancellationToken ct)
    {
        await indexes.EnsureAsync(ct);
        await markers.UpdateOneAsync(MarkerFilter(owner, dataSetVersion) & Builders<DemoSeedMarkerDocument>.Filter.Eq(x => x.Status, "pending"),
            Builders<DemoSeedMarkerDocument>.Update.Set(x => x.Status, status), new UpdateOptions { Collation = Collation.Simple }, ct);
    }

    private static FilterDefinition<T> OwnerFilter<T>(UserIdentity owner) =>
        Builders<T>.Filter.Eq("owner.issuer", owner.Issuer) & Builders<T>.Filter.Eq("owner.subject", owner.Subject);
    private static FilterDefinition<DemoSeedMarkerDocument> MarkerFilter(UserIdentity owner, string version) =>
        OwnerFilter<DemoSeedMarkerDocument>(owner) & Builders<DemoSeedMarkerDocument>.Filter.Eq(x => x.DataSetVersion, version);
}
