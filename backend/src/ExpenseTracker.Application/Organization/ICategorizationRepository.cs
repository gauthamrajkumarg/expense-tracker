using ExpenseTracker.Application.Identity;
using ExpenseTracker.Domain.Categories;
using ExpenseTracker.Domain.Organization;
using ExpenseTracker.Domain.Transactions;

namespace ExpenseTracker.Application.Organization;

public interface ICategorizationRepository
{
    Task<IReadOnlyList<CategorizationRule>> ListRulesAsync(UserIdentity owner, CancellationToken cancellationToken);
    Task<CategorizationRule?> FindRuleAsync(UserIdentity owner, Guid id, CancellationToken cancellationToken);
    Task CreateRuleAsync(UserIdentity owner, CategorizationRule rule, CancellationToken cancellationToken);
    Task<bool> TryUpdateRuleAsync(UserIdentity owner, CategorizationRule rule, long expectedVersion, CancellationToken cancellationToken);
    Task<IReadOnlyList<FinancialTransaction>> ListCandidatesAsync(UserIdentity owner, string transactionType, CancellationToken cancellationToken);
    Task<bool> TryAssignAsync(UserIdentity owner, Guid transactionId, long expectedVersion, Category category,
        Guid ruleId, DateTimeOffset now, CancellationToken cancellationToken);
}
