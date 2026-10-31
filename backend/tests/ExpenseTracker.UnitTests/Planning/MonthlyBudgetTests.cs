using ExpenseTracker.Domain.Planning;
using Xunit;

namespace ExpenseTracker.UnitTests.Planning;

public sealed class MonthlyBudgetTests
{
    [Fact]
    public void Rejects_non_positive_amount_and_preserves_optimistic_version()
    {
        Assert.ThrowsAny<Exception>(() => MonthlyBudget.Create(Guid.NewGuid(), "2026-10", "0", DateTimeOffset.UtcNow));
        var budget = MonthlyBudget.Create(Guid.NewGuid(), "2026-10", "500", DateTimeOffset.UtcNow);
        var updated = budget.Update("600", budget.Version, DateTimeOffset.UtcNow);
        Assert.Equal("600", updated.Amount);
        Assert.Equal(budget.Version + 1, updated.Version);
    }
}
