using MongoDB.Bson;
using MongoDB.Driver;
namespace ExpenseTracker.Infrastructure.Persistence.Imports;

internal static class ImportIndexes
{
    internal static async Task EnsureAsync(IMongoDatabase database, CancellationToken ct)
    {
        foreach (var (collection, definitions) in Definitions())
            await database.GetCollection<BsonDocument>(collection).Indexes.CreateManyAsync(definitions, ct);
    }
    private static IndexKeysDefinition<BsonDocument> Owner => Builders<BsonDocument>.IndexKeys.Ascending("owner.issuer").Ascending("owner.subject");
    private static CreateIndexModel<BsonDocument> Index(string name, IndexKeysDefinition<BsonDocument> keys, bool unique = false) =>
        new(keys, new CreateIndexOptions { Name = name, Unique = unique, Collation = Collation.Simple });
    private static CreateIndexModel<BsonDocument> Ttl(string name, string field) => new(Builders<BsonDocument>.IndexKeys.Ascending(field),
        new CreateIndexOptions { Name = name, ExpireAfter = TimeSpan.Zero, Collation = Collation.Simple });
    private static IEnumerable<(string, CreateIndexModel<BsonDocument>[])> Definitions()
    {
        yield return ("importSources", [Index("import_source_owner_account", Owner.Ascending("accountId").Ascending("archived").Ascending("_id"))]);
        yield return ("importMappingProfiles", [Index("import_profile_owner_source", Owner.Ascending("accountId").Ascending("sourceId").Ascending("_id"))]);
        yield return ("importUploads", [Index("import_upload_owner_id", Owner.Ascending("_id")), Ttl("import_upload_expiry", "expiresAt")]);
        yield return ("importDrafts", [Index("import_draft_owner_operation", Owner.Ascending("operationId"), true),
            Index("import_draft_owner_quota", Owner.Ascending("confirmed").Ascending("canceled").Ascending("expiresAt")), Ttl("import_draft_tombstone_expiry", "purgeAt")]);
        yield return ("importPreviewRows", [Index("import_row_owner_draft_number", Owner.Ascending("draftId").Ascending("rowNumber"), true), Ttl("import_row_expiry", "expiresAt")]);
        yield return ("importOwnerState", [Index("import_owner_state", Owner, true)]);
        yield return ("importJobs", [Index("import_job_owner_id", Owner.Ascending("_id")),
            Index("import_job_owner_draft", Owner.Ascending("draftId"), true), Index("import_job_claim", Builders<BsonDocument>.IndexKeys.Ascending("state").Ascending("leaseExpiresAt").Ascending("confirmedAt"))]);
        yield return ("importJobOperations", [Index("import_job_operation_owner", Owner.Ascending("operationId"), true)]);
        yield return ("importJobRows", [Index("import_job_row_owner_number", Owner.Ascending("jobId").Ascending("rowNumber"), true)]);
        yield return ("importResults", [Index("import_result_owner_number", Owner.Ascending("jobId").Ascending("rowNumber"), true)]);
        var sourceScope = Owner.Ascending("accountId").Ascending("sourceId");
        yield return ("importClaims", [Index("import_claim_owner_account_source_key", sourceScope.Ascending("sourceIdentityKey"), true),
            Index("import_claim_owner_account_source_fingerprint", sourceScope.Ascending("financialFingerprint").Ascending("transactionId")),
            Index("import_claim_owner_job_row", Owner.Ascending("jobId").Ascending("rowNumber"))]);
        yield return ("importFingerprintRevisions", [Index("import_revision_owner_account_source_fingerprint", sourceScope.Ascending("financialFingerprint"), true)]);
    }
}
