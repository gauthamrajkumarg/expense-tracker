using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Imports;
using ExpenseTracker.Application.Ledger;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Infrastructure.Persistence.Ledger;
using MongoDB.Bson;
using MongoDB.Driver;

namespace ExpenseTracker.Infrastructure.Persistence.Imports;

public sealed class MongoImportSourceRepository(IMongoDatabase database, LedgerIndexes indexes, MongoLedgerSession session) : IImportSourceRepository
{
    private readonly IMongoCollection<BsonDocument> sources = database.GetCollection<BsonDocument>("importSources");
    private readonly IMongoCollection<BsonDocument> profiles = database.GetCollection<BsonDocument>("importMappingProfiles");
    private static FilterDefinition<BsonDocument> Active => Builders<BsonDocument>.Filter.Eq("archived", false);
    public async Task<IReadOnlyList<ImportSourceView>> ListAsync(UserIdentity owner, Guid accountId, CancellationToken ct)
    {
        await indexes.EnsureAsync(ct);
        var documents = await sources.FindLedger(session, ImportDocuments.Owned(owner) & Active & Builders<BsonDocument>.Filter.Eq("accountId", accountId.ToString("D"))).Sort(new BsonDocument("_id", 1)).ToListAsync(ct);
        return documents.Select(ImportDocuments.Decode<ImportSourceView>).ToArray();
    }
    public async Task<ImportSourceView?> FindAsync(UserIdentity owner, Guid id, CancellationToken ct)
    {
        await indexes.EnsureAsync(ct);
        var document = await ImportDocuments.Find(sources, session, ImportDocuments.Id(owner, id) & Active, ct);
        return document is null ? null : ImportDocuments.Decode<ImportSourceView>(document);
    }
    public async Task SaveAsync(UserIdentity owner, ImportSourceView source, long expectedVersion, CancellationToken ct)
    {
        await indexes.EnsureAsync(ct);
        var document = ImportDocuments.Resource(owner, source.Id, source.Version, source);
        document.Add("accountId", source.AccountId.ToString("D")).Add("archived", false);
        await Save(sources, owner, source.Id, document, expectedVersion, ct);
    }
    public async Task ArchiveAsync(UserIdentity owner, Guid id, long expectedVersion, CancellationToken ct)
    {
        await indexes.EnsureAsync(ct);
        var current = await FindAsync(owner, id, ct) ?? throw new LedgerNotFoundException();
        ResourceName.RequireVersion(expectedVersion, current.Version);
        var result = await sources.UpdateOneAsync(session.Require(), ImportDocuments.Id(owner, id) & Active & Builders<BsonDocument>.Filter.Eq("version", expectedVersion),
            Builders<BsonDocument>.Update.Set("archived", true).Inc("version", 1), new UpdateOptions { Collation = Collation.Simple }, ct);
        if (result.MatchedCount != 1) throw Changed();
    }
    public async Task<IReadOnlyList<ImportMappingProfileView>> ListProfilesAsync(UserIdentity owner, Guid sourceId, CancellationToken ct)
    {
        await indexes.EnsureAsync(ct);
        var docs = await profiles.FindLedger(session, ImportDocuments.Owned(owner) & Builders<BsonDocument>.Filter.Eq("sourceId", sourceId.ToString("D"))).Sort(new BsonDocument("_id", 1)).ToListAsync(ct);
        return docs.Select(ImportDocuments.Decode<ImportMappingProfileView>).ToArray();
    }
    public async Task<ImportMappingProfileView?> FindProfileAsync(UserIdentity owner, Guid id, CancellationToken ct)
    {
        await indexes.EnsureAsync(ct);
        var document = await ImportDocuments.Find(profiles, session, ImportDocuments.Id(owner, id), ct);
        return document is null ? null : ImportDocuments.Decode<ImportMappingProfileView>(document);
    }
    public async Task SaveProfileAsync(UserIdentity owner, ImportMappingProfileView profile, long expectedVersion, CancellationToken ct)
    {
        await indexes.EnsureAsync(ct);
        var document = ImportDocuments.Resource(owner, profile.Id, profile.Version, profile);
        document.Add("accountId", profile.AccountId.ToString("D")).Add("sourceId", profile.SourceId.ToString("D"));
        await Save(profiles, owner, profile.Id, document, expectedVersion, ct);
    }
    public async Task DeleteProfileAsync(UserIdentity owner, Guid sourceId, Guid id, long expectedVersion, CancellationToken ct)
    {
        await indexes.EnsureAsync(ct);
        if (expectedVersion < 1) throw Changed();
        var current = await FindProfileAsync(owner, id, ct) ?? throw new LedgerNotFoundException();
        if (current.SourceId != sourceId) throw new LedgerNotFoundException();
        var result = await profiles.DeleteOneAsync(session.Require(), ImportDocuments.Id(owner, id) & Builders<BsonDocument>.Filter.Eq("sourceId", sourceId.ToString("D"))
            & Builders<BsonDocument>.Filter.Eq("version", expectedVersion), ImportDocuments.DeleteOptions, ct);
        if (result.DeletedCount != 1) throw Changed();
    }
    private async Task Save(IMongoCollection<BsonDocument> collection, UserIdentity owner, Guid id, BsonDocument document, long expectedVersion, CancellationToken ct)
    {
        try
        {
            if (expectedVersion == 0) await collection.InsertOneAsync(session.Require(), document, cancellationToken: ct);
            else
            {
                var result = await collection.ReplaceOneAsync(session.Require(), ImportDocuments.Id(owner, id) & Builders<BsonDocument>.Filter.Eq("version", expectedVersion), document, ImportDocuments.ReplaceOptions, ct);
                if (result.MatchedCount != 1) throw Changed();
            }
        }
        catch (MongoWriteException error) when (error.WriteError.Category == ServerErrorCategory.DuplicateKey) { throw Changed(); }
    }
    private static LedgerConflictException Changed() => new("The import resource changed. Reload and retry.");
}
