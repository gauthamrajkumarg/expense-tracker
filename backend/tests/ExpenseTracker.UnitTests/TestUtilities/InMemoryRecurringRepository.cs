using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Recurring;
using ExpenseTracker.Application.Transactions;
using ExpenseTracker.Domain.Recurring;
using ExpenseTracker.Domain.Transactions;

namespace ExpenseTracker.Testing;

internal sealed class InMemoryRecurringRepository(ITransactionRepository transactions) : IRecurringRepository
{
    private readonly Dictionary<(string Issuer, string Subject, string Fingerprint), RecurringDecision> decisions = [];
    private readonly object gate = new();
    public async Task<IReadOnlyList<FinancialTransaction>> ListExpenseTransactionsAsync(UserIdentity owner, int max, CancellationToken ct) =>
        await transactions.ListAsync(owner, new(TransactionType: "expense"), null, max, ct);
    public Task<IReadOnlyList<RecurringDecision>> ListDecisionsAsync(UserIdentity owner, CancellationToken ct)
    {
        lock (gate) return Task.FromResult<IReadOnlyList<RecurringDecision>>(decisions.Where(x =>
            x.Key.Issuer == owner.Issuer && x.Key.Subject == owner.Subject).Select(x => x.Value).ToArray());
    }
    public Task<RecurringDecision?> FindDecisionAsync(UserIdentity owner, string fingerprint, CancellationToken ct)
    {
        lock (gate) return Task.FromResult(decisions.GetValueOrDefault(Key(owner, fingerprint)));
    }
    public Task CreateDecisionAsync(UserIdentity owner, RecurringDecision decision, CancellationToken ct)
    {
        lock (gate) decisions.Add(Key(owner, decision.Fingerprint), decision);
        return Task.CompletedTask;
    }
    public Task<bool> TryReplaceDecisionAsync(UserIdentity owner, RecurringDecision decision, long expectedVersion, CancellationToken ct)
    {
        lock (gate)
        {
            var key = Key(owner, decision.Fingerprint);
            if (!decisions.TryGetValue(key, out var current) || current.Version != expectedVersion) return Task.FromResult(false);
            decisions[key] = decision; return Task.FromResult(true);
        }
    }
    private static (string, string, string) Key(UserIdentity owner, string fingerprint) =>
        (owner.Issuer, owner.Subject, fingerprint);
}
