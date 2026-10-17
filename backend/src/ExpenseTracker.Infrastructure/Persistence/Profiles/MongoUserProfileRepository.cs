using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Profiles;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Profiles;
using MongoDB.Driver;

namespace ExpenseTracker.Infrastructure.Persistence.Profiles;

public sealed class MongoUserProfileRepository(IMongoDatabase database) : IUserProfileRepository
{
    private readonly IMongoCollection<UserProfileDocument> profiles = database.GetCollection<UserProfileDocument>("userProfiles");

    public async Task<UserProfile?> FindAsync(UserIdentity identity, CancellationToken cancellationToken)
    {
        var document = await profiles.Find(OwnerFilter(identity), new FindOptions { Collation = Collation.Simple })
            .FirstOrDefaultAsync(cancellationToken);
        return document?.ToDomain();
    }

    public async Task<UserProfile> GetOrCreateAsync(UserIdentity identity, UserProfile candidate,
        CancellationToken cancellationToken)
    {
        EnsureOwner(identity, candidate);
        var document = UserProfileDocument.FromDomain(candidate);
        var insert = Builders<UserProfileDocument>.Update
            .SetOnInsert(profile => profile.ProfileId, document.ProfileId)
            .SetOnInsert(profile => profile.DisplayName, document.DisplayName)
            .SetOnInsert(profile => profile.Email, document.Email)
            .SetOnInsert(profile => profile.HomeCurrency, document.HomeCurrency)
            .SetOnInsert(profile => profile.CreatedAt, document.CreatedAt)
            .SetOnInsert(profile => profile.UpdatedAt, document.UpdatedAt)
            .SetOnInsert(profile => profile.Version, document.Version);
        try
        {
            // The equality filter supplies _id on insertion. Existing documents are never changed.
            var stored = await profiles.FindOneAndUpdateAsync(OwnerFilter(identity), insert,
                new FindOneAndUpdateOptions<UserProfileDocument>
                { IsUpsert = true, ReturnDocument = ReturnDocument.After, Collation = Collation.Simple },
                cancellationToken);
            return stored.ToDomain();
        }
        catch (MongoCommandException error) when (error.Code == 11000)
        {
            // Two first requests can race to upsert; the unique owner key determines the winner.
            var stored = await FindAsync(identity, cancellationToken);
            if (stored is null) throw;
            return stored;
        }
    }

    public async Task<bool> TryUpdateAsync(UserIdentity identity, UserProfile profile, long expectedVersion,
        CancellationToken cancellationToken)
    {
        EnsureOwner(identity, profile);
        if (expectedVersion < 1 || profile.Version != checked(expectedVersion + 1))
            throw new InvalidOperationException("Profile version must advance exactly once.");
        var filter = UpdateFilter(identity, profile.Id, expectedVersion);
        var result = await profiles.ReplaceOneAsync(filter, UserProfileDocument.FromDomain(profile),
            new ReplaceOptions { Collation = Collation.Simple }, cancellationToken);
        return result.MatchedCount == 1;
    }

    internal static FilterDefinition<UserProfileDocument> OwnerFilter(UserIdentity identity)
    {
        var owner = OwnerKey.Create(identity.Issuer, identity.Subject);
        return Builders<UserProfileDocument>.Filter.Eq(document => document.Owner,
            new ProfileOwnerDocument { Issuer = owner.Issuer, Subject = owner.Subject });
    }

    internal static FilterDefinition<UserProfileDocument> UpdateFilter(UserIdentity identity, Guid profileId, long expectedVersion) =>
        OwnerFilter(identity)
        & Builders<UserProfileDocument>.Filter.Eq(document => document.ProfileId, profileId.ToString("D"))
        & Builders<UserProfileDocument>.Filter.Eq(document => document.Version, expectedVersion);

    private static void EnsureOwner(UserIdentity identity, UserProfile profile)
    {
        if (profile.OwnerKey != OwnerKey.Create(identity.Issuer, identity.Subject))
            throw new InvalidOperationException("Profile owner mismatch.");
    }
}
