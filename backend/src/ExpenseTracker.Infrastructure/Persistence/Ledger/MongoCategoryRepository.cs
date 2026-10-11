using ExpenseTracker.Application.Categories;
using ExpenseTracker.Application.Identity;
using ExpenseTracker.Domain.Categories;
using ExpenseTracker.Domain.Common;
using MongoDB.Driver;

namespace ExpenseTracker.Infrastructure.Persistence.Ledger;

public sealed class MongoCategoryRepository(IMongoDatabase database, LedgerIndexes indexes) : ICategoryRepository
{
    private readonly IMongoCollection<CategoryDocument> categories = database.GetCollection<CategoryDocument>("categories");

    public async Task<IReadOnlyList<Category>> ListAsync(UserIdentity owner, string? type, bool includeArchived, CancellationToken cancellationToken)
    {
        await indexes.EnsureAsync(cancellationToken);
        var filter = VisibleFilter(owner);
        if (type is not null) filter &= Builders<CategoryDocument>.Filter.Eq(c => c.TransactionType, type);
        if (!includeArchived) filter &= Builders<CategoryDocument>.Filter.Eq(c => c.Status, "active");
        var documents = await categories.Find(filter, new FindOptions { Collation = Collation.Simple })
            .SortBy(c => c.TransactionType).ThenBy(c => c.NormalizedName).ThenBy(c => c.Id).ToListAsync(cancellationToken);
        return documents.Select(c => c.ToDomain()).ToArray();
    }

    public async Task<Category?> FindAsync(UserIdentity owner, Guid id, CancellationToken cancellationToken)
    {
        await indexes.EnsureAsync(cancellationToken);
        var document = await categories.Find(VisibleFilter(owner) & Builders<CategoryDocument>.Filter.Eq(c => c.Id, id.ToString("D")),
            new FindOptions { Collation = Collation.Simple }).FirstOrDefaultAsync(cancellationToken);
        return document?.ToDomain();
    }

    public async Task CreateAsync(UserIdentity owner, Category category, CancellationToken cancellationToken)
    {
        EnsureOwner(owner, category);
        await indexes.EnsureAsync(cancellationToken);
        try { await categories.InsertOneAsync(CategoryDocument.FromDomain(category), cancellationToken: cancellationToken); }
        catch (MongoWriteException error) when (error.WriteError.Category == ServerErrorCategory.DuplicateKey)
        { throw new LedgerConflictException("An active category with this name and type already exists."); }
    }

    public async Task<bool> TryUpdateAsync(UserIdentity owner, Category category, long expectedVersion, CancellationToken cancellationToken)
    {
        EnsureOwner(owner, category);
        if (expectedVersion < 1 || category.Version != checked(expectedVersion + 1))
            throw new InvalidOperationException("Category version must advance exactly once.");
        await indexes.EnsureAsync(cancellationToken);
        try
        {
            var result = await categories.ReplaceOneAsync(UpdateFilter(owner, category.Id, expectedVersion),
                CategoryDocument.FromDomain(category), new ReplaceOptions { Collation = Collation.Simple }, cancellationToken);
            return result.MatchedCount == 1;
        }
        catch (MongoWriteException error) when (error.WriteError.Category == ServerErrorCategory.DuplicateKey)
        { throw new LedgerConflictException("An active category with this name and type already exists."); }
    }

    internal static FilterDefinition<CategoryDocument> OwnerFilter(UserIdentity owner) =>
        Builders<CategoryDocument>.Filter.Eq(c => c.Owner, LedgerOwnerDocument.FromIdentity(owner));

    internal static FilterDefinition<CategoryDocument> VisibleFilter(UserIdentity owner) =>
        OwnerFilter(owner) | Builders<CategoryDocument>.Filter.Eq(c => c.Owner, null);

    internal static FilterDefinition<CategoryDocument> UpdateFilter(UserIdentity owner, Guid id, long expectedVersion) =>
        OwnerFilter(owner) & Builders<CategoryDocument>.Filter.Eq(c => c.Id, id.ToString("D"))
        & Builders<CategoryDocument>.Filter.Eq(c => c.Version, expectedVersion);

    private static void EnsureOwner(UserIdentity owner, Category category)
    {
        if (category.OwnerKey != OwnerKey.Create(owner.Issuer, owner.Subject)) throw new InvalidOperationException("Category owner mismatch.");
    }
}
