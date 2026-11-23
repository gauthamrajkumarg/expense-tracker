using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Ledger;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Recurring;

namespace ExpenseTracker.Application.Recurring;

public sealed class RecurringService(IRecurringRepository repository, TimeProvider timeProvider)
{
    public async Task<RecurringOverview> ListAsync(UserIdentity owner, bool includeDismissed,
        CancellationToken cancellationToken)
    {
        var transactions = await repository.ListExpenseTransactionsAsync(owner, 5001, cancellationToken);
        if (transactions.Count > 5000)
            throw new InvalidOperationException("Recurring analysis supports at most 5000 transactions.");
        var candidates = RecurringDetector.Detect(transactions);
        var decisions = (await repository.ListDecisionsAsync(owner, cancellationToken))
            .Where(x => x.IsActive).ToDictionary(x => x.Fingerprint);
        var confirmed = new List<RecurringCandidateView>();
        var likely = new List<RecurringCandidateView>();
        var dismissed = new List<RecurringCandidateView>();
        foreach (var candidate in candidates)
        {
            decisions.TryGetValue(candidate.Fingerprint, out var decision);
            var view = View(candidate, decision);
            if (decision?.State == "confirmed") confirmed.Add(view);
            else if (decision?.State == "dismissed") { if (includeDismissed) dismissed.Add(view); }
            else likely.Add(view);
        }
        return new(confirmed, likely, dismissed);
    }

    public async Task<RecurringDecision> PutDecisionAsync(UserIdentity owner, string fingerprint,
        PutRecurringDecisionCommand command, CancellationToken cancellationToken)
    {
        RecurringDecision.ValidateFingerprint(fingerprint);
        await RequireCandidate(owner, fingerprint, cancellationToken);
        var current = await repository.FindDecisionAsync(owner, fingerprint, cancellationToken);
        if (current is null)
        {
            if (command.ExpectedVersion.HasValue)
                throw new LedgerConflictException("The recurring decision changed. Reload and retry.");
            var created = RecurringDecision.Create(Key(owner), fingerprint, command.State, command.DisplayName,
                command.CorrectedCadence, timeProvider.GetUtcNow());
            await repository.CreateDecisionAsync(owner, created, cancellationToken);
            return created;
        }
        if (!command.ExpectedVersion.HasValue)
            throw new LedgerConflictException("The recurring decision version is required.");
        var updated = current.Update(command.State, command.DisplayName, command.CorrectedCadence,
            command.ExpectedVersion.Value, timeProvider.GetUtcNow());
        if (!await repository.TryReplaceDecisionAsync(owner, updated, command.ExpectedVersion.Value, cancellationToken))
            throw Changed();
        return updated;
    }

    public async Task<RecurringDecision> ResetDecisionAsync(UserIdentity owner, string fingerprint,
        long version, CancellationToken cancellationToken)
    {
        RecurringDecision.ValidateFingerprint(fingerprint);
        var current = await repository.FindDecisionAsync(owner, fingerprint, cancellationToken) ??
            throw new LedgerNotFoundException();
        var reset = current.Reset(version, timeProvider.GetUtcNow());
        if (!await repository.TryReplaceDecisionAsync(owner, reset, version, cancellationToken)) throw Changed();
        return reset;
    }

    private async Task RequireCandidate(UserIdentity owner, string fingerprint, CancellationToken ct)
    {
        var transactions = await repository.ListExpenseTransactionsAsync(owner, 5001, ct);
        if (transactions.Count > 5000) throw new InvalidOperationException("Recurring analysis supports at most 5000 transactions.");
        if (!RecurringDetector.Detect(transactions).Any(x => x.Fingerprint == fingerprint)) throw new LedgerNotFoundException();
    }

    private static RecurringCandidateView View(RecurringCandidate candidate, RecurringDecision? decision) =>
        new(candidate, decision?.DisplayName ?? candidate.DisplayName,
            decision?.CorrectedCadence ?? candidate.Cadence, decision?.State ?? "undecided", decision?.Version);
    private static OwnerKey Key(UserIdentity owner) => OwnerKey.Create(owner.Issuer, owner.Subject);
    private static LedgerConflictException Changed() => new("The recurring decision changed. Reload and retry.");
}
