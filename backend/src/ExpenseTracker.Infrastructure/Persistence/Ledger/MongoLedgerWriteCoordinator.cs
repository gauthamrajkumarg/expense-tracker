using ExpenseTracker.Application.Ledger;
using ExpenseTracker.Domain.Common;
using MongoDB.Driver;

namespace ExpenseTracker.Infrastructure.Persistence.Ledger;

public sealed class MongoLedgerSession
{
    internal IClientSessionHandle? Current { get; set; }
    internal IClientSessionHandle Require() => Current ?? throw new InvalidOperationException("A ledger write transaction is required.");
}

public sealed class MongoLedgerWriteCoordinator(IMongoClient client, LedgerIndexes indexes, MongoLedgerSession session) : ILedgerWriteCoordinator
{
    public async Task<T> ExecuteAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken)
    {
        if (session.Current is not null) return await operation(cancellationToken);
        await indexes.EnsureAsync(cancellationToken);
        using var handle = await client.StartSessionAsync(cancellationToken: cancellationToken);
        session.Current = handle;
        try
        {
            return await handle.WithTransactionAsync((_, ct) => operation(ct),
                new TransactionOptions(readConcern: ReadConcern.Snapshot, writeConcern: WriteConcern.WMajority), cancellationToken);
        }
        catch (MongoException error) when (IsRetryableConflict(error))
        {
            throw new LedgerConflictException("The ledger changed. Reload and retry with its current version.");
        }
        finally { session.Current = null; }
    }

    internal static bool IsRetryableConflict(MongoException error) => error.HasErrorLabel("TransientTransactionError");
}

internal static class MongoLedgerReads
{
    internal static IFindFluent<T, T> FindLedger<T>(this IMongoCollection<T> collection, MongoLedgerSession session, FilterDefinition<T> filter) =>
        session.Current is { } current ? collection.Find(current, filter, new FindOptions { Collation = Collation.Simple }) :
        collection.Find(filter, new FindOptions { Collation = Collation.Simple });
}
