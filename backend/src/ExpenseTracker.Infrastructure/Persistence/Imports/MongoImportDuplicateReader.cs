using System.Collections.Immutable;
using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Imports;
using ExpenseTracker.Infrastructure.Persistence.Ledger;
using MongoDB.Bson;
using MongoDB.Driver;
namespace ExpenseTracker.Infrastructure.Persistence.Imports;

public sealed class MongoImportDuplicateReader(IMongoDatabase database, LedgerIndexes indexes, MongoLedgerSession session) : IImportDuplicateReader
{
    public async Task<IReadOnlyDictionary<string, ImportHardIdentityMatch>> ReadIdentitiesAsync(UserIdentity owner, Guid accountId, Guid sourceId,
        IReadOnlyCollection<string> sourceIdentityKeys, CancellationToken ct)
    {
        await indexes.EnsureAsync(ct);
        var filter = ImportDocuments.Owned(owner) & Builders<BsonDocument>.Filter.Eq("accountId", accountId.ToString("D"))
            & Builders<BsonDocument>.Filter.Eq("sourceId", sourceId.ToString("D")) & Builders<BsonDocument>.Filter.In("sourceIdentityKey", sourceIdentityKeys);
        var claims = await database.GetCollection<BsonDocument>("importClaims").FindLedger(session, filter).ToListAsync(ct);
        return claims.ToDictionary(x => x["sourceIdentityKey"].AsString,
            x => new ImportHardIdentityMatch(x["financialFingerprint"].AsString, Guid.Parse(x["transactionId"].AsString)), StringComparer.Ordinal);
    }
    public async Task<IReadOnlyDictionary<string, ImportCandidateBaseline>> ReadAsync(UserIdentity owner, Guid accountId, Guid sourceId,
        IReadOnlyCollection<string> fingerprints, CancellationToken ct)
    {
        await indexes.EnsureAsync(ct);
        var scope = ImportDocuments.Owned(owner) & Builders<BsonDocument>.Filter.Eq("accountId", accountId.ToString("D"))
            & Builders<BsonDocument>.Filter.Eq("sourceId", sourceId.ToString("D")) & Builders<BsonDocument>.Filter.In("financialFingerprint", fingerprints);
        var revisions = await database.GetCollection<BsonDocument>("importFingerprintRevisions").FindLedger(session, scope).ToListAsync(ct);
        var claims = await database.GetCollection<BsonDocument>("importClaims").FindLedger(session, scope).ToListAsync(ct);
        return fingerprints.Distinct(StringComparer.Ordinal).ToDictionary(key => key, key => new ImportCandidateBaseline(
            revisions.FirstOrDefault(x => x["financialFingerprint"].AsString == key)?.GetValue("revision", 0L).ToInt64() ?? 0,
            claims.Where(x => x["financialFingerprint"].AsString == key).Select(x => Guid.Parse(x["transactionId"].AsString)).Distinct().OrderBy(x => x).ToImmutableArray()), StringComparer.Ordinal);
    }
}
