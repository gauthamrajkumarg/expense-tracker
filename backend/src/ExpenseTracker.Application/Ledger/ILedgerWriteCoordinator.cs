namespace ExpenseTracker.Application.Ledger;

// Keeps cross-resource reads and writes in one atomic ledger operation.
public interface ILedgerWriteCoordinator
{
    Task<T> ExecuteAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken);
}
