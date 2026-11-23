using ExpenseTracker.Application.Identity;
using ExpenseTracker.Domain.Recurring;
using ExpenseTracker.Domain.Transactions;

namespace ExpenseTracker.Application.Recurring;

public interface IRecurringRepository
{
    Task<IReadOnlyList<FinancialTransaction>> ListExpenseTransactionsAsync(UserIdentity owner, int max,
        CancellationToken cancellationToken);
    Task<IReadOnlyList<RecurringDecision>> ListDecisionsAsync(UserIdentity owner, CancellationToken cancellationToken);
    Task<RecurringDecision?> FindDecisionAsync(UserIdentity owner, string fingerprint, CancellationToken cancellationToken);
    Task CreateDecisionAsync(UserIdentity owner, RecurringDecision decision, CancellationToken cancellationToken);
    Task<bool> TryReplaceDecisionAsync(UserIdentity owner, RecurringDecision decision, long expectedVersion,
        CancellationToken cancellationToken);
}
