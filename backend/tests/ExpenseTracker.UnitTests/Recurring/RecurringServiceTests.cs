using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Ledger;
using ExpenseTracker.Application.Recurring;
using ExpenseTracker.Domain.Accounts;
using ExpenseTracker.Domain.Categories;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Money;
using ExpenseTracker.Domain.Recurring;
using ExpenseTracker.Domain.Transactions;
using Xunit;

namespace ExpenseTracker.UnitTests.Recurring;

public sealed class RecurringServiceTests
{
    private static readonly UserIdentity Owner = new("issuer", "owner");
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-21T00:00:00Z");

    [Fact]
    public async Task First_put_reconciles_confirmed_and_corrected_decisions_then_reset_restores_likely()
    {
        var repo = new FakeRepository(Rows());
        var service = new RecurringService(repo, new Clock());
        var fingerprint = Assert.Single((await service.ListAsync(Owner, false, default)).Likely).Candidate.Fingerprint;

        var created = await service.PutDecisionAsync(Owner, fingerprint,
            new("confirmed", null, null, null), default);
        Assert.Equal(1, created.Version);
        Assert.Single((await service.ListAsync(Owner, false, default)).Confirmed);

        var corrected = await service.PutDecisionAsync(Owner, fingerprint,
            new("confirmed", "Coffee membership", RecurringCadence.Quarterly, 1), default);
        var view = Assert.Single((await service.ListAsync(Owner, false, default)).Confirmed);
        Assert.Equal("Coffee membership", view.DisplayName);
        Assert.Equal(RecurringCadence.Quarterly, view.Cadence);
        Assert.Equal(2, corrected.Version);

        var reset = await service.ResetDecisionAsync(Owner, fingerprint, 2, default);
        Assert.False(reset.IsActive);
        Assert.Equal(3, reset.Events.Count);
        Assert.Single((await service.ListAsync(Owner, false, default)).Likely);
    }

    [Fact]
    public async Task Dismissed_is_hidden_by_default_and_updates_require_current_version()
    {
        var repo = new FakeRepository(Rows()); var service = new RecurringService(repo, new Clock());
        var fingerprint = Assert.Single((await service.ListAsync(Owner, false, default)).Likely).Candidate.Fingerprint;
        await service.PutDecisionAsync(Owner, fingerprint, new("dismissed", null, null, null), default);
        Assert.Empty((await service.ListAsync(Owner, false, default)).Dismissed);
        Assert.Single((await service.ListAsync(Owner, true, default)).Dismissed);
        await Assert.ThrowsAsync<LedgerConflictException>(() => service.PutDecisionAsync(Owner, fingerprint,
            new("confirmed", null, null, null), default));
        await Assert.ThrowsAsync<LedgerConflictException>(() => service.PutDecisionAsync(Owner, fingerprint,
            new("confirmed", null, null, 2), default));
    }

    [Fact]
    public async Task Unknown_or_changed_fingerprint_is_not_inherited_and_analysis_is_bounded()
    {
        var repo = new FakeRepository(Rows()); var service = new RecurringService(repo, new Clock());
        await Assert.ThrowsAsync<LedgerNotFoundException>(() => service.PutDecisionAsync(Owner,
            "v1_" + new string('f', 64), new("confirmed", null, null, null), default));
        repo.Transactions = Enumerable.Repeat(Rows()[0], 5001).ToArray();
        await Assert.ThrowsAsync<RecurringCapacityExceededException>(() => service.ListAsync(Owner, false, default));
        await Assert.ThrowsAsync<RecurringCapacityExceededException>(() => service.PutDecisionAsync(Owner,
            "v1_" + new string('a', 64), new("confirmed", null, null, null), default));
    }

    private static FinancialTransaction[] Rows() =>
    [Tx(new(2026, 1, 1)), Tx(new(2026, 2, 1)), Tx(new(2026, 3, 1))];
    private static FinancialTransaction Tx(DateOnly date)
    {
        var key = OwnerKey.Create(Owner.Issuer, Owner.Subject);
        var account = FinancialAccount.Create(key, "Wallet", "bank", CurrencyCode.Create("THB"), MoneyAmount.Create(0), Now);
        var category = Category.Create(key, "Plan", "expense", Now);
        return FinancialTransaction.Create(key, account, category, "expense", MoneyAmount.Create(100), date, null, Now, "Coffee Club");
    }
    private sealed class Clock : TimeProvider { public override DateTimeOffset GetUtcNow() => Now; }
    private sealed class FakeRepository(IReadOnlyList<FinancialTransaction> transactions) : IRecurringRepository
    {
        public IReadOnlyList<FinancialTransaction> Transactions { get; set; } = transactions;
        private readonly Dictionary<string, RecurringDecision> decisions = [];
        public Task<IReadOnlyList<FinancialTransaction>> ListExpenseTransactionsAsync(UserIdentity owner, int max, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<FinancialTransaction>>(Transactions.Take(max).ToArray());
        public Task<IReadOnlyList<RecurringDecision>> ListDecisionsAsync(UserIdentity owner, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<RecurringDecision>>(decisions.Values.ToArray());
        public Task<RecurringDecision?> FindDecisionAsync(UserIdentity owner, string fingerprint, CancellationToken ct) =>
            Task.FromResult(decisions.GetValueOrDefault(fingerprint));
        public Task CreateDecisionAsync(UserIdentity owner, RecurringDecision decision, CancellationToken ct)
        { decisions.Add(decision.Fingerprint, decision); return Task.CompletedTask; }
        public Task<bool> TryReplaceDecisionAsync(UserIdentity owner, RecurringDecision decision, long expectedVersion, CancellationToken ct)
        {
            if (!decisions.TryGetValue(decision.Fingerprint, out var current) || current.Version != expectedVersion)
                return Task.FromResult(false);
            decisions[decision.Fingerprint] = decision; return Task.FromResult(true);
        }
    }
}
