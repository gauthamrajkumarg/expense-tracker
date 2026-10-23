using ExpenseTracker.Application.Identity;
namespace ExpenseTracker.Application.Transactions;

public interface ITransactionNormalizationRepository
{
    // Appends only; the result is null if the transaction has changed or been deleted.
    // A raced older snapshot can remain audit history but is never returned as current.
    Task<TransactionNormalizationSnapshot?> AppendIfCurrentAsync(UserIdentity owner, TransactionNormalizationSnapshot snapshot, CancellationToken cancellationToken);
    Task<TransactionNormalizationSnapshot?> FindReplayAsync(UserIdentity owner, Guid operationId, Guid transactionId, long transactionVersion, string targetCurrency, CancellationToken cancellationToken);
    // No target filter: a profile change must retain the prior currency basis in ordinary reads.
    Task<TransactionNormalizationSnapshot?> FindCurrentAsync(UserIdentity owner, Guid transactionId, long transactionVersion, CancellationToken cancellationToken);
    Task<NormalizationOperation?> FindOperationAsync(UserIdentity owner, Guid operationId, CancellationToken cancellationToken);
    Task<NormalizationOperation> GetOrCreateOperationAsync(UserIdentity owner, NormalizationOperation candidate, CancellationToken cancellationToken);
    Task<NormalizationContinuation?> FindContinuationAsync(UserIdentity owner, Guid operationId, string token, CancellationToken cancellationToken);
    Task<NormalizationContinuation> GetOrCreateContinuationAsync(UserIdentity owner, Guid operationId, TransactionCursor position, CancellationToken cancellationToken);
}
