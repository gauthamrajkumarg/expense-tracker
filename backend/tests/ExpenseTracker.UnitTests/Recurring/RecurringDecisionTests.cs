using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Recurring;
using Xunit;

namespace ExpenseTracker.UnitTests.Recurring;

public sealed class RecurringDecisionTests
{
    [Fact]
    public void Decision_is_owner_scoped_versioned_and_keeps_bounded_audit()
    {
        var owner = OwnerKey.Create("issuer", "owner");
        var now = DateTimeOffset.Parse("2026-11-21T00:00:00Z");
        var decision = RecurringDecision.Create(owner, "v1_" + new string('a', 64), "confirmed", null, null, now);
        Assert.Equal(1, decision.Version);
        Assert.Single(decision.Events);
        var updated = decision.Update("dismissed", "Coffee plan", RecurringCadence.Monthly, 1, now.AddMinutes(1));
        Assert.Equal(2, updated.Version);
        Assert.Equal("dismissed", updated.State);
        Assert.Throws<LedgerConflictException>(() => decision.Update("confirmed", null, null, 2, now));
    }
}
