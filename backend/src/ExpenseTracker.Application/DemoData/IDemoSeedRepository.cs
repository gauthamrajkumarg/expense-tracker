using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Transactions;

namespace ExpenseTracker.Application.DemoData;

public sealed record DemoSeedState(string DataSetVersion, string Status, Guid[] AccountIds, Guid[] CategoryIds,
    CreateTransactionCommand[] Transactions);

public interface IDemoSeedRepository
{
    Task<DemoSeedState?> FindAsync(UserIdentity owner, string dataSetVersion, CancellationToken cancellationToken);
    // Includes archived accounts/categories and deleted transaction history.
    Task<bool> HasOwnedLedgerAsync(UserIdentity owner, CancellationToken cancellationToken);
    // Must join the ledger write transaction that created the referenced resources.
    Task InsertAsync(UserIdentity owner, DemoSeedState state, CancellationToken cancellationToken);
    Task<bool> CanResumeAsync(UserIdentity owner, DemoSeedState state, CancellationToken cancellationToken);
    Task FinishAsync(UserIdentity owner, string dataSetVersion, string status, CancellationToken cancellationToken);
}
