using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Imports;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Imports;
using ExpenseTracker.Infrastructure.Persistence.Ledger;
using MongoDB.Bson;
using MongoDB.Driver;

namespace ExpenseTracker.Infrastructure.Persistence.Imports;

public sealed class MongoImportPreparationRepository(IMongoDatabase database, LedgerIndexes indexes, MongoLedgerSession session, TimeProvider clock) : IImportPreparationRepository
{
    private readonly IMongoCollection<BsonDocument> drafts = database.GetCollection<BsonDocument>("importDrafts");
    private readonly IMongoCollection<BsonDocument> uploads = database.GetCollection<BsonDocument>("importUploads");
    private readonly IMongoCollection<BsonDocument> rows = database.GetCollection<BsonDocument>("importPreviewRows");
    private readonly IMongoCollection<BsonDocument> owners = database.GetCollection<BsonDocument>("importOwnerState");
    public async Task TouchOwnerAsync(UserIdentity owner, CancellationToken ct)
    {
        await indexes.EnsureAsync(ct);
        // Every quota transaction writes this unique exact-owner record BEFORE reading its snapshot count.
        // Mongo write conflicts restart the transaction; count+insert can never race unchecked.
        await owners.UpdateOneAsync(session.Require(), ImportDocuments.Owned(owner), Builders<BsonDocument>.Update
            .SetOnInsert("owner", ImportDocuments.Owner(owner)).Inc("revision", 1L), new UpdateOptions { IsUpsert = true, Collation = Collation.Simple }, ct);
    }
    public async Task<int> CountUnconfirmedAsync(UserIdentity owner, DateTimeOffset now, CancellationToken ct)
    {
        await indexes.EnsureAsync(ct);
        var filter = ImportDocuments.Owned(owner) & Builders<BsonDocument>.Filter.Eq("confirmed", false)
            & Builders<BsonDocument>.Filter.Eq("canceled", false) & Builders<BsonDocument>.Filter.Gt("expiresAt", now.UtcDateTime);
        return checked((int)await drafts.CountDocumentsAsync(session.Require(), filter, new CountOptions { Collation = Collation.Simple }, ct));
    }
    public async Task<ImportDraftData?> FindOperationAsync(UserIdentity owner, Guid operationId, CancellationToken ct)
    {
        await indexes.EnsureAsync(ct);
        var document = await ImportDocuments.Find(drafts, session, ImportDocuments.Owned(owner) & Builders<BsonDocument>.Filter.Eq("operationId", operationId.ToString("D")), ct);
        return document is null ? null : await WithColumns(owner, ImportDocuments.Decode<ImportDraftData>(document), ct);
    }
    public async Task<ImportDraftData?> FindAsync(UserIdentity owner, Guid draftId, CancellationToken ct)
    {
        await indexes.EnsureAsync(ct);
        var document = await ImportDocuments.Find(drafts, session, ImportDocuments.Id(owner, draftId), ct);
        return document is null ? null : await WithColumns(owner, ImportDocuments.Decode<ImportDraftData>(document), ct);
    }
    public async Task<byte[]?> ReadUploadAsync(UserIdentity owner, Guid draftId, CancellationToken ct)
    {
        await indexes.EnsureAsync(ct);
        var document = await ImportDocuments.Find(uploads, session, ImportDocuments.Id(owner, draftId) & Builders<BsonDocument>.Filter.Gt("expiresAt", clock.GetUtcNow().UtcDateTime), ct);
        return document?["bytes"].AsByteArray;
    }
    public async Task InsertAsync(UserIdentity owner, ImportDraftData draft, byte[] bytes, CancellationToken ct)
    {
        await indexes.EnsureAsync(ct);
        await drafts.InsertOneAsync(session.Require(), Draft(owner, draft), cancellationToken: ct);
        await uploads.InsertOneAsync(session.Require(), new BsonDocument { { "_id", draft.View.Id.ToString("D") }, { "owner", ImportDocuments.Owner(owner) },
            { "bytes", new BsonBinaryData(bytes) }, { "columns", ImportDocuments.Encode(draft.View.Columns.IsDefault ? [] : draft.View.Columns) }, { "expiresAt", draft.View.ExpiresAt.UtcDateTime } }, cancellationToken: ct);
    }
    public async Task ReplaceAsync(UserIdentity owner, ImportDraftData draft, long expectedVersion, bool removeUpload, CancellationToken ct)
    {
        await indexes.EnsureAsync(ct);
        var result = await drafts.ReplaceOneAsync(session.Require(), ImportDocuments.Id(owner, draft.View.Id) & Builders<BsonDocument>.Filter.Eq("version", expectedVersion),
            Draft(owner, draft), ImportDocuments.ReplaceOptions, ct);
        if (result.MatchedCount != 1) throw new LedgerConflictException("The import draft changed. Reload and retry.");
        if (removeUpload) await uploads.DeleteOneAsync(session.Require(), ImportDocuments.Id(owner, draft.View.Id), ImportDocuments.DeleteOptions, ct);
    }
    public async Task<IReadOnlyList<ImportStoredRow>> ReadRowsAsync(UserIdentity owner, Guid draftId, CancellationToken ct)
    {
        await indexes.EnsureAsync(ct);
        var documents = await rows.FindLedger(session, RowFilter(owner, draftId) & (Builders<BsonDocument>.Filter.Exists("expiresAt", false) | Builders<BsonDocument>.Filter.Gt("expiresAt", clock.GetUtcNow().UtcDateTime))).Sort(new BsonDocument("rowNumber", 1)).ToListAsync(ct);
        return documents.Select(ImportDocuments.Decode<ImportStoredRow>).ToArray();
    }
    public async Task ReplaceRowsAsync(UserIdentity owner, ImportDraftData draft, IReadOnlyList<ImportStoredRow> values, CancellationToken ct)
    {
        await indexes.EnsureAsync(ct);
        var documents = values.Select(value =>
        {
            var document = new BsonDocument { { "owner", ImportDocuments.Owner(owner) }, { "draftId", draft.View.Id.ToString("D") },
                { "rowNumber", value.Preview.RowNumber }, { "version", draft.View.Version }, { "payload", ImportDocuments.Encode(value) } };
            if (draft.View.State != ImportDraftState.Confirmed) document.Add("expiresAt", draft.View.ExpiresAt.UtcDateTime);
            return document;
        }).ToArray();
        if (documents.Sum(x => (long)x.ToBson().Length) > ImportLimits.MaxPersistedPayloadBytes) throw new DomainValidationException("rows", "The import payload limit is exceeded.");
        await rows.DeleteManyAsync(session.Require(), RowFilter(owner, draft.View.Id), ImportDocuments.DeleteOptions, ct);
        if (documents.Length > 0) await rows.InsertManyAsync(session.Require(), documents, cancellationToken: ct);
    }
    public async Task CleanupExpiredAsync(DateTimeOffset now, CancellationToken ct)
    {
        await indexes.EnsureAsync(ct);
        // Only temporary payload has expiresAt. Confirmed rows have no TTL field, including during recovery.
        var expired = Builders<BsonDocument>.Filter.Lte("expiresAt", now.UtcDateTime);
        await uploads.DeleteManyAsync(expired, ImportDocuments.DeleteOptions, ct);
        await rows.DeleteManyAsync(expired, ImportDocuments.DeleteOptions, ct);
    }
    private async Task<ImportDraftData> WithColumns(UserIdentity owner, ImportDraftData draft, CancellationToken ct)
    {
        var metadata = await uploads.FindLedger(session, ImportDocuments.Id(owner, draft.View.Id)
            & Builders<BsonDocument>.Filter.Gt("expiresAt", clock.GetUtcNow().UtcDateTime))
            .Project<BsonDocument>(new BsonDocument("columns", 1)).FirstOrDefaultAsync(ct);
        var columns = metadata is not null && metadata.TryGetValue("columns", out var payload)
            ? System.Text.Json.JsonSerializer.Deserialize<System.Collections.Immutable.ImmutableArray<ImportColumnView>>(payload.AsString) : [];
        return draft with { View = draft.View with { Columns = columns } };
    }
    private static FilterDefinition<BsonDocument> RowFilter(UserIdentity owner, Guid id) => ImportDocuments.Owned(owner) & Builders<BsonDocument>.Filter.Eq("draftId", id.ToString("D"));
    private static BsonDocument Draft(UserIdentity owner, ImportDraftData draft)
    {
        var document = ImportDocuments.Resource(owner, draft.View.Id, draft.View.Version, draft with { View = draft.View with { Columns = [] } });
        document.Add("accountId", draft.View.AccountId.ToString("D")).Add("sourceId", draft.View.SourceId.ToString("D"))
            .Add("operationId", draft.OperationId.ToString("D")).Add("confirmed", draft.View.State == ImportDraftState.Confirmed).Add("canceled", draft.Canceled);
        if (draft.View.State != ImportDraftState.Confirmed)
            document.Add("expiresAt", draft.View.ExpiresAt.UtcDateTime).Add("purgeAt", (draft.View.ExpiresAt + ImportLimits.RetryLifetime).UtcDateTime);
        return document;
    }
}
