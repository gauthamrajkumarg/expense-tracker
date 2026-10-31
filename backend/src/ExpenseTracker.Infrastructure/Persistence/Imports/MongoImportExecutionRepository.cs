using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Imports;
using ExpenseTracker.Application.Ledger;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Infrastructure.Persistence.Ledger;
using MongoDB.Bson;
using MongoDB.Driver;

namespace ExpenseTracker.Infrastructure.Persistence.Imports;

public sealed class MongoImportExecutionRepository(IMongoDatabase database, MongoLedgerSession session) : IImportExecutionRepository
{
    private IMongoCollection<BsonDocument> Collection(string name) => database.GetCollection<BsonDocument>(name);
    private static FilterDefinition<BsonDocument> Row(UserIdentity owner, Guid job, int number) => ImportDocuments.Owned(owner)
        & Builders<BsonDocument>.Filter.Eq("jobId", job.ToString("D")) & Builders<BsonDocument>.Filter.Eq("rowNumber", number);
    private static FilterDefinition<BsonDocument> Scope(UserIdentity owner, ImportExecutionRow row) => ImportDocuments.Owned(owner)
        & Builders<BsonDocument>.Filter.Eq("accountId", row.AccountId.ToString("D")) & Builders<BsonDocument>.Filter.Eq("sourceId", row.SourceId.ToString("D"));
    private static FilterDefinition<BsonDocument> Fingerprint(UserIdentity owner, ImportExecutionRow row) => Scope(owner, row)
        & Builders<BsonDocument>.Filter.Eq("financialFingerprint", row.Row.FinancialFingerprint);
    private static FilterDefinition<BsonDocument> Fence(ImportJobLease lease) => ImportDocuments.Id(lease.Owner, lease.JobId)
        & Builders<BsonDocument>.Filter.Eq("state", "running") & Builders<BsonDocument>.Filter.Eq("fencingToken", lease.FencingToken.ToString("D"))
        & new BsonDocument("$expr", new BsonDocument("$gt", new BsonArray { "$leaseExpiresAt", "$$NOW" }));
    private static LedgerConflictException Lost() => new("The import execution lease changed.");
    public async Task<ImportExecutionRow> FenceAndReadAsync(ImportJobLease lease, int rowNumber, CancellationToken ct)
    {
        var job = await Collection("importJobs").FindOneAndUpdateAsync(session.Require(), Fence(lease),
            Builders<BsonDocument>.Update.Inc("leaseRevision", 1L),
            new FindOneAndUpdateOptions<BsonDocument> { Collation = Collation.Simple, ReturnDocument = ReturnDocument.After }, ct) ?? throw Lost();
        var row = await ImportDocuments.Find(Collection("importJobRows"), session, Row(lease.Owner, lease.JobId, rowNumber), ct) ?? throw new LedgerNotFoundException();
        return new(Guid.Parse(job["accountId"].AsString), Guid.Parse(job["sourceId"].AsString), ImportDocuments.Decode<ImportPreparedRow>(row));
    }
    public async Task<ImportRowCommitResult?> ReadResultAsync(UserIdentity owner, Guid jobId, int rowNumber, CancellationToken ct)
    {
        var document = await ImportDocuments.Find(Collection("importResults"), session, Row(owner, jobId, rowNumber), ct);
        return document is null ? null : ImportDocuments.Decode<ImportRowCommitResult>(document);
    }
    public async Task<Guid> ReadOperationIdAsync(UserIdentity owner, Guid jobId, int rowNumber, CancellationToken ct)
    {
        var result = await Committed("importResults", Row(owner, jobId, rowNumber), ct) ?? throw new LedgerNotFoundException();
        return Guid.Parse(result["operationId"].AsString);
    }
    public async Task<ImportHardIdentityMatch?> ReadClaimAsync(UserIdentity owner, ImportExecutionRow row, CancellationToken ct)
    {
        var document = await ImportDocuments.Find(Collection("importClaims"), session, Scope(owner, row)
            & Builders<BsonDocument>.Filter.Eq("sourceIdentityKey", row.Row.SourceIdentityKey), ct);
        return document is null ? null : new(document["financialFingerprint"].AsString, Guid.Parse(document["transactionId"].AsString));
    }
    public async Task<bool> GuardReviewAsync(ImportJobLease lease, ImportExecutionRow row, CancellationToken ct)
    {
        var filter = Fingerprint(lease.Owner, row);
        // A real write fences snapshot readers, including two concurrent first-ever fingerprints.
        var guard = await Collection("importFingerprintRevisions").FindOneAndUpdateAsync(session.Require(), filter,
            Builders<BsonDocument>.Update.Inc("guardRevision", 1L).SetOnInsert("revision", 0L),
            new FindOneAndUpdateOptions<BsonDocument> { IsUpsert = true, ReturnDocument = ReturnDocument.After, Collation = Collation.Simple }, ct);
        var own = await Collection("importClaims").CountDocumentsAsync(session.Require(), filter
            & Builders<BsonDocument>.Filter.Eq("jobId", lease.JobId.ToString("D")), new CountOptions { Collation = Collation.Simple }, ct);
        return guard["revision"].ToInt64() - own == row.Row.CandidateBaseline.FingerprintRevision;
    }
    public async Task AcceptClaimAsync(ImportJobLease lease, ImportExecutionRow row, Guid transactionId, CancellationToken ct)
    {
        await Collection("importClaims").InsertOneAsync(session.Require(), new BsonDocument
        { { "owner", ImportDocuments.Owner(lease.Owner) }, { "accountId", row.AccountId.ToString("D") }, { "sourceId", row.SourceId.ToString("D") },
            { "sourceIdentityKey", row.Row.SourceIdentityKey }, { "financialFingerprint", row.Row.FinancialFingerprint }, { "transactionId", transactionId.ToString("D") },
            { "jobId", lease.JobId.ToString("D") }, { "rowNumber", row.Row.RowNumber }, { "operationId", row.Row.OperationId.ToString("D") } }, cancellationToken: ct);
        await Collection("importFingerprintRevisions").UpdateOneAsync(session.Require(), Fingerprint(lease.Owner, row),
            Builders<BsonDocument>.Update.Inc("revision", 1L), new UpdateOptions { Collation = Collation.Simple }, ct);
    }
    public async Task CompleteAsync(ImportJobLease lease, ImportRowCommitResult result, CancellationToken ct)
    {
        var row = await ImportDocuments.Find(Collection("importJobRows"), session, Row(lease.Owner, lease.JobId, result.RowNumber), ct) ?? throw new LedgerNotFoundException();
        var prepared = ImportDocuments.Decode<ImportPreparedRow>(row);
        var document = new BsonDocument { { "owner", ImportDocuments.Owner(lease.Owner) },
            { "jobId", lease.JobId.ToString("D") }, { "rowNumber", result.RowNumber }, { "operationId", prepared.OperationId.ToString("D") }, { "payload", ImportDocuments.Encode(result) } };
        if (result.Outcome == ImportRowOutcome.Accepted)
            document.Add("provenance", ImportDocuments.Encode(new { prepared.Original, prepared.Command, prepared.CorrectionApplied }));
        await Collection("importResults").InsertOneAsync(session.Require(), document, cancellationToken: ct);
        var counter = result.Outcome switch { ImportRowOutcome.Accepted => "accepted", ImportRowOutcome.Duplicate => "duplicate", ImportRowOutcome.Rejected => "rejected", _ => throw new InvalidOperationException("Invalid import outcome.") };
        var update = Builders<BsonDocument>.Update.Inc("version", 1L).Inc("pending", -1).Inc(counter, 1);
        if (result.Outcome == ImportRowOutcome.Accepted && result.CorrectionApplied) update = update.Inc("correctedAccepted", 1);
        var changed = await Collection("importJobs").UpdateOneAsync(session.Require(), Fence(lease), update, new UpdateOptions { Collation = Collation.Simple }, ct);
        if (changed.MatchedCount != 1) throw Lost();
        await Collection("importJobRows").DeleteOneAsync(session.Require(), Row(lease.Owner, lease.JobId, result.RowNumber), ImportDocuments.DeleteOptions, ct);
    }
    public async Task<ImportRowCommitResult?> ReconcileAsync(UserIdentity owner, Guid jobId, int rowNumber, CancellationToken ct)
    {
        if (session.Current is not null) throw new InvalidOperationException("Reconciliation requires an independent committed read.");
        var document = await Committed("importResults", Row(owner, jobId, rowNumber), ct);
        if (document is null) return null;
        var result = ImportDocuments.Decode<ImportRowCommitResult>(document);
        if (result.Outcome == ImportRowOutcome.Accepted)
        {
            // Result, receipt, and claim must describe the same committed acceptance.
            var operation = document["operationId"].AsString;
            var receipt = await Committed("transactionCreateReceipts", ImportDocuments.Owned(owner) & Builders<BsonDocument>.Filter.Eq("operationId", operation), ct);
            var claim = await Committed("importClaims", Row(owner, jobId, rowNumber) & Builders<BsonDocument>.Filter.Eq("operationId", operation), ct);
            if (receipt is null || claim is null || claim["transactionId"].AsString != result.TransactionId?.ToString("D")
                || receipt["transaction"]["_id"].AsString != result.TransactionId?.ToString("D"))
                throw new InvalidOperationException("Incomplete import commit state.");
        }
        return result;
    }
    private Task<BsonDocument?> Committed(string name, FilterDefinition<BsonDocument> filter, CancellationToken ct) =>
        Collection(name).WithReadPreference(ReadPreference.Primary).WithReadConcern(ReadConcern.Majority)
            .Find(filter, new FindOptions { Collation = Collation.Simple }).FirstOrDefaultAsync(ct)!;
}
