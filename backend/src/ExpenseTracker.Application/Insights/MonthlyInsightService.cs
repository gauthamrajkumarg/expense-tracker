using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Ledger;

namespace ExpenseTracker.Application.Insights;

public sealed class MonthlyInsightService(IInsightRepository repository)
{
    public async Task<MonthlyInsight> GetAsync(UserIdentity owner, YearMonth month, string? runwayExpense,
        CancellationToken cancellationToken)
    {
        var source = await repository.ReadAsync(owner, month.End, cancellationToken);
        var activeAccountIds = source.Accounts.Where(x => !x.IsArchived && x.Id.HasValue).Select(x => x.Id!.Value).ToHashSet();
        bool IsActive(InsightTransaction transaction) => transaction.AccountId is null || activeAccountIds.Contains(transaction.AccountId.Value);
        var rows = source.Transactions.Where(x => !x.IsDeleted && IsActive(x) && x.OccurredOn >= month.Start && x.OccurredOn <= month.End).ToArray();
        var included = rows.Where(x => x.NormalizedAmount is not null).ToArray();
        static ExactDecimal Sum(IEnumerable<InsightTransaction> rows, string type, Func<InsightTransaction, string?> amount) =>
            rows.Where(x => x.TransactionType == type).Aggregate(ExactDecimal.Zero,
                (total, row) => total + ExactDecimal.Parse(amount(row)!));
        var income = Sum(included, "income", x => x.NormalizedAmount);
        var expense = Sum(included, "expense", x => x.NormalizedAmount);
        var categories = included.GroupBy(x => x.Category).Select(group => new InsightTotal(group.Key,
            Sum(group, "income", x => x.NormalizedAmount).ToString(), Sum(group, "expense", x => x.NormalizedAmount).ToString())).ToArray();
        var originals = rows.GroupBy(x => x.Currency).Select(group => new CurrencyInsightTotal(group.Key,
            Sum(group, "income", x => x.Amount).ToString(), Sum(group, "expense", x => x.Amount).ToString())).ToArray();
        var balanceAccounts = source.Accounts.Where(x => !x.IsArchived &&
            (x.Currency is null || string.Equals(x.Currency, source.HomeCurrency, StringComparison.OrdinalIgnoreCase))).ToArray();
        var foreignAccountCount = source.Accounts.Count(x => !x.IsArchived && x.Currency is not null &&
            !string.Equals(x.Currency, source.HomeCurrency, StringComparison.OrdinalIgnoreCase));
        var balance = balanceAccounts.Aggregate(ExactDecimal.Zero,
            (total, account) => total + ExactDecimal.Parse(account.OpeningBalance));
        var eligibleHistory = source.Transactions.Where(x => !x.IsDeleted && IsActive(x) && x.OccurredOn <= month.End).ToArray();
        var history = eligibleHistory.Where(x => x.NormalizedAmount is not null).ToArray();
        balance += Sum(history, "income", x => x.NormalizedAmount) - Sum(history, "expense", x => x.NormalizedAmount);
        decimal? monthlyExpense = null;
        var sampleMonthCount = 0;
        if (runwayExpense is not null)
        {
            if (!decimal.TryParse(runwayExpense, System.Globalization.NumberStyles.Number,
                    System.Globalization.CultureInfo.InvariantCulture, out var parsed) || parsed <= 0)
                throw new ArgumentException("Runway expense must be positive.", nameof(runwayExpense));
            monthlyExpense = parsed;
        }
        else
        {
            var incompleteMonths = eligibleHistory.Where(x => x.OccurredOn < month.Start && x.NormalizedAmount is null)
                .Select(x => (x.OccurredOn.Year, x.OccurredOn.Month)).ToHashSet();
            var samples = history.Where(x => x.OccurredOn < month.Start && x.TransactionType == "expense")
                .GroupBy(x => new { x.OccurredOn.Year, x.OccurredOn.Month })
                .Where(group => !incompleteMonths.Contains((group.Key.Year, group.Key.Month)))
                .OrderByDescending(x => x.Key.Year).ThenByDescending(x => x.Key.Month).Take(3)
                .Select(group => group.Sum(x => decimal.Parse(x.NormalizedAmount!, System.Globalization.CultureInfo.InvariantCulture)))
                .ToArray();
            sampleMonthCount = samples.Length;
            if (samples.Length > 0) monthlyExpense = samples.Average();
        }
        var balanceDecimal = decimal.Parse(balance.ToString(), System.Globalization.CultureInfo.InvariantCulture);
        decimal? months = monthlyExpense is null ? null : balanceDecimal <= 0 ? 0m : balanceDecimal / monthlyExpense.Value;
        var missingCurrentCount = rows.Length - included.Length;
        var missingHistoricalCount = eligibleHistory.Count(x => x.OccurredOn < month.Start && x.NormalizedAmount is null);
        var excludedCount = missingCurrentCount + missingHistoricalCount + foreignAccountCount;
        return new MonthlyInsight(month.ToString(), source.HomeCurrency, income.ToString(), expense.ToString(),
            (income - expense).ToString(), categories, originals, excludedCount > 0, excludedCount,
            new RunwayInsight(balance.ToString(), monthlyExpense?.ToString(System.Globalization.CultureInfo.InvariantCulture),
                months, sampleMonthCount, monthlyExpense is null));
    }
}
