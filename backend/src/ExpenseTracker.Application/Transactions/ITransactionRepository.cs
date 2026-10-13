using ExpenseTracker.Application.Categories;
using ExpenseTracker.Application.Identity;
using ExpenseTracker.Domain.Transactions;

namespace ExpenseTracker.Application.Transactions;

public interface ITransactionRepository : ICategoryUsage
{
    Task<FinancialTransaction?> FindAsync(UserIdentity owner, Guid id, CancellationToken cancellationToken);
    Task<IReadOnlyList<AccountTransactionTotals>> TotalsAsync(UserIdentity owner, CancellationToken cancellationToken);
    Task<IReadOnlyList<FinancialTransaction>> ListAsync(UserIdentity owner, TransactionFilter filter, TransactionCursor? cursor, int limit, CancellationToken cancellationToken);
    Task CreateAsync(UserIdentity owner, FinancialTransaction transaction, CancellationToken cancellationToken);
    Task<bool> TryUpdateAsync(UserIdentity owner, FinancialTransaction transaction, long expectedVersion,
        bool allowArchivedAccount, bool allowArchivedCategory, CancellationToken cancellationToken);
}
