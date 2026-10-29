using System.Globalization;

namespace ExpenseTracker.Application.Insights;

public readonly record struct YearMonth(int Year, int Month)
{
    public static YearMonth Parse(string value)
    {
        if (!DateOnly.TryParseExact(value + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            throw new ArgumentException("Month must use yyyy-MM.", nameof(value));
        return new(date.Year, date.Month);
    }
    public DateOnly Start => new(Year, Month, 1);
    public DateOnly End => Start.AddMonths(1).AddDays(-1);
    public override string ToString() => $"{Year:D4}-{Month:D2}";
}

public sealed record InsightTransaction(DateOnly OccurredOn, string TransactionType, string Amount,
    string Currency, string? NormalizedAmount, string HomeCurrency, string Category, bool IsDeleted = false,
    Guid? AccountId = null);
public sealed record InsightAccount(string OpeningBalance, bool IsArchived, string? Currency = null, Guid? Id = null);
public sealed record InsightSourceData(string HomeCurrency, IReadOnlyList<InsightTransaction> Transactions,
    IReadOnlyList<InsightAccount> Accounts);
public sealed record InsightTotal(string Key, string Income, string Expense);
public sealed record CurrencyInsightTotal(string Currency, string Income, string Expense);
public sealed record RunwayInsight(string LiquidBalance, string? MonthlyExpense, decimal? Months,
    int SampleMonthCount, bool RequiresManualExpense);
public sealed record MonthlyInsight(string Month, string HomeCurrency, string Income, string Expense, string Net,
    IReadOnlyList<InsightTotal> CategoryTotals, IReadOnlyList<CurrencyInsightTotal> OriginalCurrencyTotals,
    bool IsPartial, int ExcludedCount, RunwayInsight Runway);
