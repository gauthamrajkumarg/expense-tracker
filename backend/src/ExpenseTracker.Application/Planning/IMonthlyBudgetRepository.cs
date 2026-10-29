using ExpenseTracker.Application.Identity;
using ExpenseTracker.Domain.Planning;

namespace ExpenseTracker.Application.Planning;

public interface IMonthlyBudgetRepository
{
    Task<MonthlyBudget?> FindAsync(UserIdentity owner, string month, CancellationToken cancellationToken);
    Task CreateAsync(UserIdentity owner, MonthlyBudget budget, CancellationToken cancellationToken);
    Task<bool> TryUpdateAsync(UserIdentity owner, MonthlyBudget budget, long expectedVersion, CancellationToken cancellationToken);
}
