using ExpenseTracker.Application.Accounts;
using ExpenseTracker.Application.Identity;
using ExpenseTracker.Domain.Accounts;
using ExpenseTracker.Domain.Common;
using MongoDB.Driver;

namespace ExpenseTracker.Infrastructure.Persistence.Ledger;

public sealed class MongoFinancialAccountRepository(IMongoDatabase database, LedgerIndexes indexes) : IFinancialAccountRepository
{
    private readonly IMongoCollection<FinancialAccountDocument> accounts = database.GetCollection<FinancialAccountDocument>("financialAccounts");

    public async Task<IReadOnlyList<FinancialAccount>> ListAsync(UserIdentity owner, bool includeArchived, CancellationToken cancellationToken)
    {
        await indexes.EnsureAsync(cancellationToken);
        var filter = OwnerFilter(owner);
        if (!includeArchived) filter &= Builders<FinancialAccountDocument>.Filter.Eq(a => a.Status, "active");
        var documents = await accounts.Find(filter, new FindOptions { Collation = Collation.Simple })
            .SortBy(a => a.NormalizedName).ThenBy(a => a.Id).ToListAsync(cancellationToken);
        return documents.Select(a => a.ToDomain()).ToArray();
    }

    public async Task<FinancialAccount?> FindAsync(UserIdentity owner, Guid id, CancellationToken cancellationToken)
    {
        await indexes.EnsureAsync(cancellationToken);
        var document = await accounts.Find(OwnerFilter(owner) & Builders<FinancialAccountDocument>.Filter.Eq(a => a.Id, id.ToString("D")),
            new FindOptions { Collation = Collation.Simple }).FirstOrDefaultAsync(cancellationToken);
        return document?.ToDomain();
    }

    public async Task CreateAsync(UserIdentity owner, FinancialAccount account, CancellationToken cancellationToken)
    {
        EnsureOwner(owner, account);
        await indexes.EnsureAsync(cancellationToken);
        try { await accounts.InsertOneAsync(FinancialAccountDocument.FromDomain(account), cancellationToken: cancellationToken); }
        catch (MongoWriteException error) when (error.WriteError.Category == ServerErrorCategory.DuplicateKey)
        { throw new LedgerConflictException("An active account with this name already exists."); }
    }

    public async Task<bool> TryUpdateAsync(UserIdentity owner, FinancialAccount account, long expectedVersion, CancellationToken cancellationToken)
    {
        EnsureOwner(owner, account);
        if (expectedVersion < 1 || account.Version != checked(expectedVersion + 1))
            throw new InvalidOperationException("Account version must advance exactly once.");
        await indexes.EnsureAsync(cancellationToken);
        try
        {
            var result = await accounts.ReplaceOneAsync(UpdateFilter(owner, account.Id, expectedVersion),
                FinancialAccountDocument.FromDomain(account), new ReplaceOptions { Collation = Collation.Simple }, cancellationToken);
            return result.MatchedCount == 1;
        }
        catch (MongoWriteException error) when (error.WriteError.Category == ServerErrorCategory.DuplicateKey)
        { throw new LedgerConflictException("An active account with this name already exists."); }
    }

    internal static FilterDefinition<FinancialAccountDocument> OwnerFilter(UserIdentity owner) =>
        Builders<FinancialAccountDocument>.Filter.Eq(a => a.Owner, LedgerOwnerDocument.FromIdentity(owner));

    internal static FilterDefinition<FinancialAccountDocument> UpdateFilter(UserIdentity owner, Guid id, long expectedVersion) =>
        OwnerFilter(owner) & Builders<FinancialAccountDocument>.Filter.Eq(a => a.Id, id.ToString("D"))
        & Builders<FinancialAccountDocument>.Filter.Eq(a => a.Version, expectedVersion);

    private static void EnsureOwner(UserIdentity owner, FinancialAccount account)
    {
        if (account.OwnerKey != OwnerKey.Create(owner.Issuer, owner.Subject)) throw new InvalidOperationException("Account owner mismatch.");
    }
}
