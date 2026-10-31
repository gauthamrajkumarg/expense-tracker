using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Insights;
using Xunit;

namespace ExpenseTracker.UnitTests.Insights;

public sealed class MonthlyInsightServiceTests
{
    private static readonly UserIdentity Owner = new("issuer", "owner");

    [Fact]
    public async Task Aggregates_selected_month_and_reports_missing_normalizations_without_current_rate_fallback()
    {
        var repository = new FakeInsights(
            [
                new InsightTransaction(new DateOnly(2026, 10, 2), "income", "1000", "USD", "1000", "THB", "Salary"),
                new InsightTransaction(new DateOnly(2026, 10, 3), "expense", "200", "USD", "200", "THB", "Food"),
                new InsightTransaction(new DateOnly(2026, 10, 4), "expense", "50", "EUR", null, "THB", "Travel"),
                new InsightTransaction(new DateOnly(2026, 9, 30), "expense", "999", "THB", "999", "THB", "Food"),
            ],
            [new InsightAccount("100", false)]);
        var result = await new MonthlyInsightService(repository).GetAsync(Owner, YearMonth.Parse("2026-10"), null, default);
        Assert.Equal("1000", result.Income);
        Assert.Equal("200", result.Expense);
        Assert.Equal("800", result.Net);
        Assert.True(result.IsPartial);
        Assert.Equal(1, result.ExcludedCount);
        Assert.Contains(result.OriginalCurrencyTotals, item => item.Currency == "EUR" && item.Expense == "50");
    }

    [Fact]
    public async Task Runway_uses_active_opening_balances_and_all_normalized_history_through_month_end()
    {
        var repository = new FakeInsights(
            [
                new InsightTransaction(new DateOnly(2026, 9, 1), "income", "300", "THB", "300", "THB", "Salary"),
                new InsightTransaction(new DateOnly(2026, 10, 2), "expense", "100", "THB", "100", "THB", "Food"),
                new InsightTransaction(new DateOnly(2026, 11, 1), "expense", "999", "THB", "999", "THB", "Food"),
            ],
            [new InsightAccount("-50", false), new InsightAccount("1000", true)]);
        var result = await new MonthlyInsightService(repository).GetAsync(Owner, YearMonth.Parse("2026-10"), "50", default);
        Assert.Equal("150", result.Runway.LiquidBalance);
        Assert.Equal("50", result.Runway.MonthlyExpense);
        Assert.Equal(3m, result.Runway.Months);
        Assert.False(result.Runway.RequiresManualExpense);
    }

    [Fact]
    public async Task Runway_averages_up_to_three_complete_prior_months_without_manual_input()
    {
        var repository = new FakeInsights(
            [
                new InsightTransaction(new DateOnly(2026, 8, 2), "expense", "100", "THB", "100", "THB", "Food"),
                new InsightTransaction(new DateOnly(2026, 9, 2), "expense", "200", "THB", "200", "THB", "Food"),
            ], [new InsightAccount("600", false)]);
        var result = await new MonthlyInsightService(repository).GetAsync(Owner, YearMonth.Parse("2026-10"), null, default);
        Assert.Equal("150", result.Runway.MonthlyExpense);
        Assert.Equal(2, result.Runway.SampleMonthCount);
        Assert.Equal(2m, result.Runway.Months);
        Assert.False(result.Runway.RequiresManualExpense);
    }

    [Fact]
    public async Task Runway_excludes_archived_accounts_foreign_opening_balances_and_incomplete_history()
    {
        var active = Guid.NewGuid();
        var archived = Guid.NewGuid();
        var repository = new FakeInsights(
            [
                new InsightTransaction(new DateOnly(2026, 9, 2), "expense", "100", "THB", "100", "THB", "Food", AccountId: active),
                new InsightTransaction(new DateOnly(2026, 9, 3), "expense", "10", "USD", null, "THB", "Food", AccountId: active),
                new InsightTransaction(new DateOnly(2026, 10, 2), "income", "999", "THB", "999", "THB", "Salary", AccountId: archived),
            ],
            [
                new InsightAccount("500", false, "THB", active),
                new InsightAccount("1000", true, "THB", archived),
                new InsightAccount("20", false, "USD", Guid.NewGuid()),
            ]);

        var result = await new MonthlyInsightService(repository).GetAsync(Owner, YearMonth.Parse("2026-10"), null, default);

        Assert.Equal("400", result.Runway.LiquidBalance);
        Assert.Null(result.Runway.MonthlyExpense);
        Assert.True(result.IsPartial);
        Assert.Equal(2, result.ExcludedCount);
    }

    private sealed class FakeInsights(IReadOnlyList<InsightTransaction> transactions, IReadOnlyList<InsightAccount> accounts) : IInsightRepository
    {
        public Task<InsightSourceData> ReadAsync(UserIdentity owner, DateOnly through, CancellationToken cancellationToken) =>
            Task.FromResult(new InsightSourceData("THB", transactions, accounts));
    }
}
