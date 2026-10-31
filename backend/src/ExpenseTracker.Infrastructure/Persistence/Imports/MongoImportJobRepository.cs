using System.Collections.Immutable;
using System.Text;
using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Imports;
using ExpenseTracker.Application.Ledger;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Imports;
using ExpenseTracker.Infrastructure.Persistence.Ledger;
using MongoDB.Bson;
using MongoDB.Driver;

namespace ExpenseTracker.Infrastructure.Persistence.Imports;

public sealed class MongoImportJobRepository(IMongoDatabase database, LedgerIndexes indexes, MongoLedgerSession session,
    TimeProvider clock, ILedgerWriteCoordinator writes, IImportPreparationRepository preparation) : IImportJobRepository
{
    private static UpdateDefinition<BsonDocument> Pipeline(BsonDocument[] stages) => new PipelineUpdateDefinition<BsonDocument>(stages);
    private static FilterDefinitionBuilder<BsonDocument> F => Builders<BsonDocument>.Filter;
    private static UpdateDefinitionBuilder<BsonDocument> U => Builders<BsonDocument>.Update;
    private IMongoCollection<BsonDocument> Collection(string name) => database.GetCollection<BsonDocument>(name);
    private IMongoCollection<BsonDocument> Jobs => Collection("importJobs");
    private static FilterDefinition<BsonDocument> JobRows(UserIdentity owner, Guid id) => ImportDocuments.Owned(owner) & F.Eq("jobId", id.ToString("D"));
    private static FilterDefinition<BsonDocument> Unexpired(string field) => new BsonDocument("$expr", new BsonDocument("$gt", new BsonArray { "$" + field, "$$NOW" }));
    private static FilterDefinition<BsonDocument> Fence(ImportJobLease lease) => ImportDocuments.Id(lease.Owner, lease.JobId)
        & F.Eq("state", "running") & F.Eq("fencingToken", lease.FencingToken.ToString("D")) & Unexpired("leaseExpiresAt");
    private static LedgerConflictException Changed() => new("The import job changed. Reload and retry.");
    public async Task<ImportJobView?> FindAsync(UserIdentity owner, Guid jobId, CancellationToken ct)
    {
        await indexes.EnsureAsync(ct);
        var filter = ImportDocuments.Id(owner, jobId);
        var doc = await ImportDocuments.Find(Jobs, session, filter, ct);
        if (doc is null) return null;
        var retryable = doc["state"].AsString == "failed" && doc.GetValue("retryable", false).AsBoolean
            && await Jobs.FindLedger(session, filter & Unexpired("expiresAt")).AnyAsync(ct);
        return View(doc, retryable);
    }
    public async Task<ImportJobView?> FindDraftAsync(UserIdentity owner, Guid draftId, CancellationToken ct)
    {
        var doc = await ImportDocuments.Find(Jobs, session, ImportDocuments.Owned(owner) & F.Eq("draftId", draftId.ToString("D")), ct);
        return doc is null ? null : View(doc);
    }
    public async Task<ImportJobOperation?> FindOperationAsync(UserIdentity owner, Guid operationId, CancellationToken ct)
    {
        var doc = await ImportDocuments.Find(Collection("importJobOperations"), session, ImportDocuments.Owned(owner) & F.Eq("operationId", operationId.ToString("D")), ct);
        return doc is null ? null : ImportDocuments.Decode<ImportJobOperation>(doc);
    }
    public async Task EnsureQuotaAsync(UserIdentity owner, bool additionalPayload, CancellationToken ct)
    {
        var owned = ImportDocuments.Owned(owner);
        if (await Jobs.CountDocumentsAsync(session.Require(), owned & F.In("state", new[] { "pending", "running" }), new CountOptions { Collation = Collation.Simple }, ct) > 0) throw Changed();
        if (additionalPayload && await Jobs.CountDocumentsAsync(session.Require(), owned & F.Gt("pending", 0) & (F.In("state", new[] { "pending", "running" }) | (F.Eq("state", "failed") & F.Eq("retryable", true))), new CountOptions { Collation = Collation.Simple }, ct) >= 3) throw Changed();
    }
    public async Task<ImportJobView> CreateAsync(UserIdentity owner, FrozenImportDraft draft, ConfirmImportCommand command, CancellationToken ct)
    {
        var id = Guid.NewGuid();
        var rows = draft.Rows.Select(row => new BsonDocument { { "owner", ImportDocuments.Owner(owner) }, { "jobId", id.ToString("D") }, { "rowNumber", row.RowNumber }, { "payload", ImportDocuments.Encode(row) } }).ToArray();
        if (rows.Sum(row => (long)row.ToBson().Length) > ImportLimits.MaxPersistedPayloadBytes) throw new DomainValidationException("rows", "The import payload limit is exceeded.");
        var doc = new BsonDocument { { "_id", id.ToString("D") }, { "owner", ImportDocuments.Owner(owner) }, { "draftId", draft.Id.ToString("D") },
            { "accountId", draft.AccountId.ToString("D") }, { "sourceId", draft.SourceId.ToString("D") }, { "confirmationFingerprint", draft.ConfirmationFingerprint },
            { "state", "pending" }, { "version", 1L }, { "total", rows.Length }, { "pending", rows.Length }, { "accepted", 0 }, { "duplicate", 0 }, { "rejected", 0 }, { "correctedAccepted", 0 }, { "retryable", false } };
        await Jobs.InsertOneAsync(session.Require(), doc, cancellationToken: ct);
        // Server time is authoritative for retention as well as lease fences.
        await Jobs.UpdateOneAsync(session.Require(), ImportDocuments.Id(owner, id), Pipeline(new BsonDocument[] { new("$set", new BsonDocument { { "confirmedAt", "$$NOW" }, { "expiresAt", new BsonDocument("$add", new BsonArray { "$$NOW", 604800000L }) } }) }), new UpdateOptions { Collation = Collation.Simple }, ct);
        if (rows.Length > 0) await Collection("importJobRows").InsertManyAsync(session.Require(), rows, cancellationToken: ct);
        await Collection("importPreviewRows").DeleteManyAsync(session.Require(), ImportDocuments.Owned(owner) & F.Eq("draftId", draft.Id.ToString("D")), ImportDocuments.DeleteOptions, ct);
        await Operation(owner, command.OperationId, new(id, "confirm", draft.Id, command.ExpectedVersion, draft.ConfirmationFingerprint), ct);
        return (await FindAsync(owner, id, ct))!;
    }
    private Task Operation(UserIdentity owner, Guid operation, ImportJobOperation value, CancellationToken ct) => Collection("importJobOperations").InsertOneAsync(session.Require(), new BsonDocument
    { { "owner", ImportDocuments.Owner(owner) }, { "operationId", operation.ToString("D") }, { "payload", ImportDocuments.Encode(value) } }, cancellationToken: ct);
    public async Task<ImportJobView> RequeueAsync(UserIdentity owner, ImportJobView job, RetryImportCommand command, CancellationToken ct)
    {
        var changed = await Jobs.UpdateOneAsync(session.Require(), ImportDocuments.Id(owner, job.Id) & F.Eq("version", command.ExpectedVersion) & F.Eq("state", "failed") & F.Eq("retryable", true) & Unexpired("expiresAt"),
            U.Set("state", "pending").Set("retryable", false).Inc("version", 1L).Unset("fencingToken").Unset("leaseExpiresAt"), new UpdateOptions { Collation = Collation.Simple }, ct);
        if (changed.MatchedCount != 1) throw Changed();
        await Operation(owner, command.OperationId, new(job.Id, "retry", job.Id, command.ExpectedVersion), ct);
        return (await FindAsync(owner, job.Id, ct))!;
    }
    public async Task<ImportJobLease?> TryClaimNextAsync(Guid workerId, CancellationToken ct)
    {
        await indexes.EnsureAsync(ct);
        var filter = F.Eq("state", "pending") | (F.Eq("state", "running") & new BsonDocument("$expr", new BsonDocument("$lte", new BsonArray { "$leaseExpiresAt", "$$NOW" })));
        var token = Guid.NewGuid();
        var doc = await Jobs.FindOneAndUpdateAsync(filter, Pipeline(new BsonDocument[] { new("$set", new BsonDocument
        { { "state", "running" }, { "fencingToken", token.ToString("D") }, { "workerId", workerId.ToString("D") }, { "retryable", false },
            { "leaseExpiresAt", new BsonDocument("$add", new BsonArray { "$$NOW", 60000 }) }, { "version", new BsonDocument("$add", new BsonArray { "$version", 1L }) } }) }),
            new FindOneAndUpdateOptions<BsonDocument> { Collation = Collation.Simple, ReturnDocument = ReturnDocument.After, Sort = new BsonDocument("confirmedAt", 1) }, ct);
        return doc is null ? null : Lease(doc);
    }
    public async Task<ImportJobLease?> RenewAsync(ImportJobLease lease, CancellationToken ct)
    {
        var doc = await Jobs.FindOneAndUpdateAsync(Fence(lease), Pipeline(new BsonDocument[] { new("$set", new BsonDocument("leaseExpiresAt", new BsonDocument("$add", new BsonArray { "$$NOW", 60000 }))) }),
            new FindOneAndUpdateOptions<BsonDocument> { Collation = Collation.Simple, ReturnDocument = ReturnDocument.After }, ct);
        return doc is null ? null : Lease(doc);
    }
    public async Task<IReadOnlyList<int>> ReadPendingAsync(ImportJobLease lease, CancellationToken ct)
    {
        if (await Jobs.Find(Fence(lease), new FindOptions { Collation = Collation.Simple }).FirstOrDefaultAsync(ct) is null) throw Changed();
        return (await Collection("importJobRows").Find(JobRows(lease.Owner, lease.JobId), new FindOptions { Collation = Collation.Simple }).Sort(new BsonDocument("rowNumber", 1)).Limit(50).ToListAsync(ct)).Select(doc => doc["rowNumber"].AsInt32).ToArray();
    }
    public async Task FinishTurnAsync(ImportJobLease lease, bool failed, CancellationToken ct)
    {
        BsonValue complete = new BsonDocument("$eq", new BsonArray { "$pending", 0 });
        var state = new BsonDocument("$cond", new BsonArray { complete, "completed", failed ? "failed" : "pending" });
        await Jobs.UpdateOneAsync(Fence(lease), Pipeline(new BsonDocument[] { new("$set", new BsonDocument { { "state", state },
            { "retryable", failed ? new BsonDocument("$gt", new BsonArray { "$pending", 0 }) : BsonBoolean.False }, { "version", new BsonDocument("$add", new BsonArray { "$version", 1L }) } }),
            new("$unset", new BsonArray { "fencingToken", "leaseExpiresAt", "workerId" }) }), new UpdateOptions { Collation = Collation.Simple }, ct);
    }
    public async Task<ImportResultPage> ListResultsAsync(UserIdentity owner, Guid jobId, string? cursor, int limit, CancellationToken ct)
    {
        var job = await FindAsync(owner, jobId, ct) ?? throw new LedgerNotFoundException();
        var after = 0;
        if (cursor is not null)
        {
            try
            {
                var parts = Encoding.UTF8.GetString(Convert.FromBase64String(cursor)).Split(':');
                if (parts.Length != 3 || parts[0] != jobId.ToString("D") || parts[1] != job.Version.ToString(System.Globalization.CultureInfo.InvariantCulture) || !int.TryParse(parts[2], out after) || after < 0) throw Changed();
            }
            catch (FormatException) { throw new DomainValidationException("cursor", "The continuation is invalid."); }
        }
        var values = await Collection("importResults").Find(JobRows(owner, jobId) & F.Gt("rowNumber", after), new FindOptions { Collation = Collation.Simple }).Sort(new BsonDocument("rowNumber", 1)).Limit(limit + 1).ToListAsync(ct);
        var page = values.Take(limit).Select(ImportDocuments.Decode<ImportRowCommitResult>).ToImmutableArray();
        var next = values.Count > limit ? Convert.ToBase64String(Encoding.UTF8.GetBytes($"{jobId:D}:{job.Version}:{page[^1].RowNumber}")) : null;
        return new(jobId, job.Version, page, next);
    }
    public async Task CleanupExpiredAsync(CancellationToken ct)
    {
        await indexes.EnsureAsync(ct);
        await preparation.CleanupExpiredAsync(clock.GetUtcNow(), ct);
        var expired = F.Eq("state", "failed") & F.Eq("retryable", true) & new BsonDocument("$expr", new BsonDocument("$lte", new BsonArray { "$expiresAt", "$$NOW" }));
        foreach (var job in await Jobs.Find(expired, new FindOptions { Collation = Collation.Simple }).Limit(50).ToListAsync(ct))
        {
            var owner = new UserIdentity(job["owner"]["issuer"].AsString, job["owner"]["subject"].AsString);
            var id = Guid.Parse(job["_id"].AsString); var rowFilter = JobRows(owner, id);
            var unfinished = await Committed("importJobRows", rowFilter, ct);
            var completed = await Committed("importResults", rowFilter, ct);
            await ReconcilePayload(owner, id, job, unfinished, completed, ct);
            await writes.ExecuteAsync(async token =>
            {
                await preparation.TouchOwnerAsync(owner, token);
                var changed = await Jobs.UpdateOneAsync(session.Require(), ImportDocuments.Id(owner, id) & expired & F.Eq("version", job["version"]),
                    U.Set("retryable", false).Set("pending", 0).Inc("rejected", unfinished.Count).Inc("version", 1L), new UpdateOptions { Collation = Collation.Simple }, token);
                if (changed.MatchedCount == 0) return false;
                var expiredResults = unfinished.Select(row =>
                {
                    var prepared = ImportDocuments.Decode<ImportPreparedRow>(row);
                    return new BsonDocument { { "owner", ImportDocuments.Owner(owner) },
                        { "jobId", id.ToString("D") }, { "rowNumber", prepared.RowNumber }, { "operationId", prepared.OperationId.ToString("D") },
                        { "payload", ImportDocuments.Encode(new ImportRowCommitResult(prepared.RowNumber, ImportRowOutcome.Rejected, prepared.CorrectionApplied, "retry_expired", null)) } };
                }).ToArray();
                if (expiredResults.Length > 0) await Collection("importResults").InsertManyAsync(session.Require(), expiredResults, cancellationToken: token);
                await Collection("importJobRows").DeleteManyAsync(session.Require(), rowFilter, ImportDocuments.DeleteOptions, token);
                return true;
            }, ct);
        }
    }
    private Task<List<BsonDocument>> Committed(string name, FilterDefinition<BsonDocument> filter, CancellationToken ct) =>
        Collection(name).WithReadPreference(ReadPreference.Primary).WithReadConcern(ReadConcern.Majority)
            .Find(filter, new FindOptions { Collation = Collation.Simple }).ToListAsync(ct);
    private static InvalidOperationException Incomplete() => new("Incomplete import recovery state.");
    private async Task ReconcilePayload(UserIdentity owner, Guid id, BsonDocument job, List<BsonDocument> unfinished, List<BsonDocument> completed, CancellationToken ct)
    {
        if (session.Current is not null) throw new InvalidOperationException("Reconciliation requires an independent committed read.");
        // Read bounded job sets once, then correlate in memory. No per-row database round trips.
        if (unfinished.Count != job["pending"].AsInt32 || completed.Count + unfinished.Count != job["total"].AsInt32) throw Incomplete();
        var pendingNumbers = unfinished.Select(row => row["rowNumber"].AsInt32).ToHashSet();
        if (completed.Any(row => pendingNumbers.Contains(row["rowNumber"].AsInt32))) throw Incomplete();
        var accepted = completed.Where(row => ImportDocuments.Decode<ImportRowCommitResult>(row).Outcome == ImportRowOutcome.Accepted).ToArray();
        if (accepted.Length == 0) return;
        var operations = accepted.Select(row => row["operationId"].AsString).ToArray();
        var receipts = ByOperation(await Committed("transactionCreateReceipts", ImportDocuments.Owned(owner) & F.In("operationId", operations), ct));
        var claims = ByOperation(await Committed("importClaims", JobRows(owner, id) & F.In("operationId", operations), ct));
        foreach (var row in accepted)
        {
            var result = ImportDocuments.Decode<ImportRowCommitResult>(row); var operation = row["operationId"].AsString;
            if (!receipts.TryGetValue(operation, out var receipt) || !claims.TryGetValue(operation, out var claim)
                || claim["rowNumber"].AsInt32 != row["rowNumber"].AsInt32 || result.RowNumber != row["rowNumber"].AsInt32
                || claim["transactionId"].AsString != result.TransactionId?.ToString("D") || receipt["transaction"]["_id"].AsString != result.TransactionId?.ToString("D")) throw Incomplete();
        }
    }
    private static Dictionary<string, BsonDocument> ByOperation(List<BsonDocument> documents)
    {
        var indexed = new Dictionary<string, BsonDocument>(StringComparer.Ordinal);
        foreach (var document in documents)
            if (!indexed.TryAdd(document["operationId"].AsString, document)) throw Incomplete();
        return indexed;
    }
    private ImportJobView View(BsonDocument doc, bool serverRetryable = false)
    {
        var state = Enum.Parse<ImportJobState>(doc["state"].AsString, true);
        var expiry = doc.TryGetValue("expiresAt", out var date) ? new DateTimeOffset(date.ToUniversalTime()) : (DateTimeOffset?)null;
        int Count(string name) => doc[name].AsInt32;
        return new(Guid.Parse(doc["_id"].AsString), Guid.Parse(doc["draftId"].AsString), Guid.Parse(doc["sourceId"].AsString), Guid.Parse(doc["accountId"].AsString), state, doc["version"].ToInt64(),
            Count("total"), Count("pending"), Count("accepted"), Count("duplicate"), Count("rejected"), Count("correctedAccepted"), Count("accepted") > 0 && (Count("pending") > 0 || Count("rejected") > 0),
            serverRetryable, expiry);
    }
    private static ImportJobLease Lease(BsonDocument doc) => new(Guid.Parse(doc["_id"].AsString), new(doc["owner"]["issuer"].AsString, doc["owner"]["subject"].AsString),
        Guid.Parse(doc["fencingToken"].AsString), new DateTimeOffset(doc["leaseExpiresAt"].ToUniversalTime()));
}
