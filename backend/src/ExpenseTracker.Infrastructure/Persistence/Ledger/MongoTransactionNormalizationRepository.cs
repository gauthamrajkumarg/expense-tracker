using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Transactions;
using ExpenseTracker.Domain.Common;
using MongoDB.Driver;
namespace ExpenseTracker.Infrastructure.Persistence.Ledger;

public sealed class MongoTransactionNormalizationRepository(IMongoDatabase database, LedgerIndexes indexes) : ITransactionNormalizationRepository
{
    private readonly IMongoCollection<TransactionNormalizationDocument> snapshots = database.GetCollection<TransactionNormalizationDocument>("transactionNormalizations");
    private readonly IMongoCollection<NormalizationOperationDocument> operations = database.GetCollection<NormalizationOperationDocument>("normalizationOperations");
    private readonly IMongoCollection<NormalizationContinuationDocument> continuations = database.GetCollection<NormalizationContinuationDocument>("normalizationContinuations");

    public async Task<TransactionNormalizationSnapshot?> AppendIfCurrentAsync(UserIdentity owner, TransactionNormalizationSnapshot snapshot, CancellationToken cancellationToken)
    {
        if (snapshot.OwnerKey != OwnerKey.Create(owner.Issuer, owner.Subject)) throw new InvalidOperationException("Snapshot owner mismatch.");
        await indexes.EnsureAsync(cancellationToken);
        if (!await IsCurrent(owner, snapshot.TransactionId, snapshot.TransactionVersion, cancellationToken)) return null;
        TransactionNormalizationSnapshot? persisted;
        try
        {
            await snapshots.InsertOneAsync(TransactionNormalizationDocument.FromSnapshot(snapshot), cancellationToken: cancellationToken);
            persisted = snapshot;
        }
        catch (MongoWriteException error) when (error.WriteError.Category == ServerErrorCategory.DuplicateKey)
        {
            persisted = await FindReplayAsync(owner, snapshot.OperationId, snapshot.TransactionId, snapshot.TransactionVersion, snapshot.TargetCurrency, cancellationToken);
            if (persisted is null) throw;
        }
        // The source remains untouched. If an edit won the race, this append is retained only as audit history.
        return await IsCurrent(owner, snapshot.TransactionId, snapshot.TransactionVersion, cancellationToken) ? persisted : null;
    }

    public async Task<TransactionNormalizationSnapshot?> FindReplayAsync(UserIdentity owner, Guid operationId, Guid transactionId, long transactionVersion, string targetCurrency, CancellationToken cancellationToken)
    {
        await indexes.EnsureAsync(cancellationToken);
        var f = Builders<TransactionNormalizationDocument>.Filter;
        var filter = SnapshotVersion(owner, transactionId, transactionVersion) & f.Eq(x => x.OperationId, operationId.ToString("D")) & f.Eq(x => x.TargetCurrency, targetCurrency);
        return (await snapshots.Find(filter, Simple()).FirstOrDefaultAsync(cancellationToken))?.ToSnapshot();
    }

    public async Task<TransactionNormalizationSnapshot?> FindCurrentAsync(UserIdentity owner, Guid transactionId, long transactionVersion, CancellationToken cancellationToken)
    {
        await indexes.EnsureAsync(cancellationToken);
        var document = await snapshots.Find(SnapshotVersion(owner, transactionId, transactionVersion), Simple())
            .SortByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).FirstOrDefaultAsync(cancellationToken);
        // Final exact owner/version/live query guards edits or deletes even when a caller supplies an old version.
        return document is not null && await IsCurrent(owner, transactionId, transactionVersion, cancellationToken) ? document.ToSnapshot() : null;
    }

    public async Task<NormalizationOperation?> FindOperationAsync(UserIdentity owner, Guid operationId, CancellationToken cancellationToken)
    {
        await indexes.EnsureAsync(cancellationToken);
        var found = await operations.Find(OperationFilter<NormalizationOperationDocument>(owner, operationId), Simple()).FirstOrDefaultAsync(cancellationToken);
        return found is null ? null : new(Guid.Parse(found.OperationId), found.TargetCurrency);
    }

    public async Task<NormalizationOperation> GetOrCreateOperationAsync(UserIdentity owner, NormalizationOperation candidate, CancellationToken cancellationToken)
    {
        await indexes.EnsureAsync(cancellationToken);
        var document = new NormalizationOperationDocument { Owner = LedgerOwnerDocument.FromIdentity(owner), OperationId = candidate.OperationId.ToString("D"), TargetCurrency = candidate.TargetCurrency };
        try { await operations.InsertOneAsync(document, cancellationToken: cancellationToken); }
        catch (MongoWriteException error) when (error.WriteError.Category == ServerErrorCategory.DuplicateKey) { }
        return await FindOperationAsync(owner, candidate.OperationId, cancellationToken) ?? throw new InvalidOperationException("Normalization operation was not persisted.");
    }

    public async Task<NormalizationContinuation?> FindContinuationAsync(UserIdentity owner, Guid operationId, string token, CancellationToken cancellationToken)
    {
        await indexes.EnsureAsync(cancellationToken);
        var filter = OperationFilter<NormalizationContinuationDocument>(owner, operationId) & Builders<NormalizationContinuationDocument>.Filter.Eq(x => x.Token, token);
        return (await continuations.Find(filter, Simple()).FirstOrDefaultAsync(cancellationToken))?.ToContinuation();
    }

    public async Task<NormalizationContinuation> GetOrCreateContinuationAsync(UserIdentity owner, Guid operationId, TransactionCursor position, CancellationToken cancellationToken)
    {
        await indexes.EnsureAsync(cancellationToken);
        var document = new NormalizationContinuationDocument { Owner = LedgerOwnerDocument.FromIdentity(owner), OperationId = operationId.ToString("D"), Position = position.Encode() };
        try { await continuations.InsertOneAsync(document, cancellationToken: cancellationToken); }
        catch (MongoWriteException error) when (error.WriteError.Category == ServerErrorCategory.DuplicateKey) { }
        var filter = OperationFilter<NormalizationContinuationDocument>(owner, operationId) & Builders<NormalizationContinuationDocument>.Filter.Eq(x => x.Position, position.Encode());
        return (await continuations.Find(filter, Simple()).SingleAsync(cancellationToken)).ToContinuation();
    }

    private Task<bool> IsCurrent(UserIdentity owner, Guid id, long version, CancellationToken ct) => database.GetCollection<TransactionDocument>("transactions")
        .Find(MongoTransactionRepository.UpdateFilter(owner, id, version), Simple()).AnyAsync(ct);
    private static FindOptions Simple() => new() { Collation = Collation.Simple };
    private static FilterDefinition<T> Owner<T>(UserIdentity owner) => Builders<T>.Filter.Eq("owner.issuer", owner.Issuer) & Builders<T>.Filter.Eq("owner.subject", owner.Subject);
    private static FilterDefinition<T> OperationFilter<T>(UserIdentity owner, Guid operation) => Owner<T>(owner) & Builders<T>.Filter.Eq("operationId", operation.ToString("D"));
    private static FilterDefinition<TransactionNormalizationDocument> SnapshotVersion(UserIdentity owner, Guid id, long version) => Owner<TransactionNormalizationDocument>(owner)
        & Builders<TransactionNormalizationDocument>.Filter.Eq(x => x.TransactionId, id.ToString("D")) & Builders<TransactionNormalizationDocument>.Filter.Eq(x => x.TransactionVersion, version);
}
