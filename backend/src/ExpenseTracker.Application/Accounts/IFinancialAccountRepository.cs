using ExpenseTracker.Application.Identity;
using ExpenseTracker.Domain.Accounts;

namespace ExpenseTracker.Application.Accounts;

public interface IFinancialAccountRepository
{
    Task<IReadOnlyList<FinancialAccount>> ListAsync(UserIdentity owner, bool includeArchived, CancellationToken cancellationToken);
    Task<FinancialAccount?> FindAsync(UserIdentity owner, Guid id, CancellationToken cancellationToken);
    Task CreateAsync(UserIdentity owner, FinancialAccount account, CancellationToken cancellationToken);
    Task<bool> TryUpdateAsync(UserIdentity owner, FinancialAccount account, long expectedVersion, CancellationToken cancellationToken);
}
