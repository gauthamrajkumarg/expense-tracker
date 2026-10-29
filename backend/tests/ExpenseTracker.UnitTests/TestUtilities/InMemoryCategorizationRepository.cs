using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Organization;
using ExpenseTracker.Domain.Categories;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Organization;
using ExpenseTracker.Domain.Transactions;

namespace ExpenseTracker.Testing;

internal sealed class InMemoryCategorizationRepository : ICategorizationRepository
{
    private readonly Dictionary<Guid, CategorizationRule> rules = [];
    private readonly object gate = new();

    public Task<IReadOnlyList<CategorizationRule>> ListRulesAsync(UserIdentity owner, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (gate) return Task.FromResult<IReadOnlyList<CategorizationRule>>(rules.Values
            .Where(x => x.OwnerKey == Key(owner)).OrderBy(x => x.Priority).ThenBy(x => x.CreatedAt).ToArray());
    }
    public Task<CategorizationRule?> FindRuleAsync(UserIdentity owner, Guid id, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (gate) return Task.FromResult(rules.TryGetValue(id, out var rule) && rule.OwnerKey == Key(owner) ? rule : null);
    }
    public Task CreateRuleAsync(UserIdentity owner, CategorizationRule rule, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (rule.OwnerKey != Key(owner)) throw new InvalidOperationException("Rule owner mismatch.");
        lock (gate) rules.Add(rule.Id, rule);
        return Task.CompletedTask;
    }
    public Task<bool> TryUpdateRuleAsync(UserIdentity owner, CategorizationRule rule, long expectedVersion, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (gate)
        {
            if (!rules.TryGetValue(rule.Id, out var current) || current.OwnerKey != Key(owner) || current.Version != expectedVersion)
                return Task.FromResult(false);
            rules[rule.Id] = rule;
            return Task.FromResult(true);
        }
    }
    public Task<IReadOnlyList<FinancialTransaction>> ListCandidatesAsync(UserIdentity owner, string transactionType, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<FinancialTransaction>>([]);
    public Task<bool> TryAssignAsync(UserIdentity owner, Guid transactionId, long expectedVersion, Category category,
        Guid ruleId, DateTimeOffset now, CancellationToken ct) => Task.FromResult(false);
    private static OwnerKey Key(UserIdentity owner) => OwnerKey.Create(owner.Issuer, owner.Subject);
}
