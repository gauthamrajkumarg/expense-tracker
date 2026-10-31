using ExpenseTracker.Application.Insights;
using ExpenseTracker.Domain.Planning;

namespace ExpenseTracker.Api.Contracts;

public sealed record PutMonthlyBudgetRequest(string Amount, long? Version);
public sealed record MonthlyBudgetResponse(Guid Id, string Month, string Amount, string Currency, DateTimeOffset UpdatedAt, long Version)
{
    public static MonthlyBudgetResponse FromDomain(MonthlyBudget budget) => new(budget.Id, budget.Month, budget.Amount, budget.Currency, budget.UpdatedAt, budget.Version);
}
public sealed record MonthlyInsightResponse(string Month, string HomeCurrency, string Income, string Expense, string Net,
    IReadOnlyList<InsightTotal> CategoryTotals, IReadOnlyList<CurrencyInsightTotal> OriginalCurrencyTotals,
    bool IsPartial, int ExcludedCount, RunwayInsight Runway)
{
    public static MonthlyInsightResponse FromApplication(MonthlyInsight insight) => new(insight.Month, insight.HomeCurrency,
        insight.Income, insight.Expense, insight.Net, insight.CategoryTotals, insight.OriginalCurrencyTotals,
        insight.IsPartial, insight.ExcludedCount, insight.Runway);
}
