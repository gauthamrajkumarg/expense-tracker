using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Planning;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Planning;
using ExpenseTracker.Infrastructure.Persistence.Ledger;
using MongoDB.Driver;

namespace ExpenseTracker.Infrastructure.Persistence.Planning;

public sealed class MongoMonthlyBudgetRepository(IMongoDatabase database) : IMonthlyBudgetRepository
{
    private readonly IMongoCollection<MonthlyBudgetDocument> collection = database.GetCollection<MonthlyBudgetDocument>("monthlyBudgets");
    private static FilterDefinition<MonthlyBudgetDocument> Owner(UserIdentity owner) =>
        Builders<MonthlyBudgetDocument>.Filter.Eq("owner.issuer", owner.Issuer) & Builders<MonthlyBudgetDocument>.Filter.Eq("owner.subject", owner.Subject);
    private Task EnsureIndexAsync(CancellationToken ct) => collection.Indexes.CreateOneAsync(
        new CreateIndexModel<MonthlyBudgetDocument>(Builders<MonthlyBudgetDocument>.IndexKeys
            .Ascending("owner.issuer").Ascending("owner.subject").Ascending(x => x.Month),
            new CreateIndexOptions { Unique = true, Name = "ux_owner_month" }), cancellationToken: ct);
    public async Task<MonthlyBudget?> FindAsync(UserIdentity owner, string month, CancellationToken ct)
    { await EnsureIndexAsync(ct); return (await collection.Find(Owner(owner) & Builders<MonthlyBudgetDocument>.Filter.Eq(x => x.Month, month)).FirstOrDefaultAsync(ct))?.ToDomain(); }
    public async Task CreateAsync(UserIdentity owner, MonthlyBudget budget, CancellationToken ct)
    {
        await EnsureIndexAsync(ct);
        try { await collection.InsertOneAsync(MonthlyBudgetDocument.FromDomain(LedgerOwnerDocument.FromDomain(OwnerKey.Create(owner.Issuer, owner.Subject)), budget), cancellationToken: ct); }
        catch (MongoWriteException error) when (error.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        { throw new LedgerConflictException("A budget already exists for this month."); }
    }
    public async Task<bool> TryUpdateAsync(UserIdentity owner, MonthlyBudget budget, long expectedVersion, CancellationToken ct)
    {
        await EnsureIndexAsync(ct); return (await collection.ReplaceOneAsync(Owner(owner) & Builders<MonthlyBudgetDocument>.Filter.Eq(x => x.Id, budget.Id.ToString("D")) & Builders<MonthlyBudgetDocument>.Filter.Eq(x => x.Version, expectedVersion),
            MonthlyBudgetDocument.FromDomain(LedgerOwnerDocument.FromDomain(OwnerKey.Create(owner.Issuer, owner.Subject)), budget), cancellationToken: ct)).MatchedCount == 1;
    }
}
