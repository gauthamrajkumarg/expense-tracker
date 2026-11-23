using ExpenseTracker.Domain.Money;
using ExpenseTracker.Domain.Recurring;
using ExpenseTracker.Domain.Transactions;

namespace ExpenseTracker.Application.Recurring;

public static class RecurringDetector
{
    public static IReadOnlyList<RecurringCandidate> Detect(IReadOnlyList<FinancialTransaction> transactions)
    {
        ArgumentNullException.ThrowIfNull(transactions);
        return transactions.Where(x => !x.IsDeleted && x.TransactionType == "expense" && x.NormalizedMerchant is not null)
            .GroupBy(x => (Merchant: x.NormalizedMerchant!, Currency: x.Currency.Value))
            .Where(group => group.Count() >= 3)
            .Select(DetectGroup)
            .Where(x => x is not null)
            .Cast<RecurringCandidate>()
            .OrderBy(x => x.NextExpectedDate).ThenBy(x => x.Fingerprint, StringComparer.Ordinal).ToArray();
    }

    private static RecurringCandidate? DetectGroup(IGrouping<(string Merchant, string Currency), FinancialTransaction> group)
    {
        var rows = group.OrderBy(x => x.OccurredOn).ThenBy(x => x.Id).ToArray();
        var gaps = rows.Zip(rows.Skip(1), (left, right) => right.OccurredOn.DayNumber - left.OccurredOn.DayNumber).ToArray();
        var ranked = RecurringCadence.All.Select((cadence, order) => new
        {
            Cadence = cadence,
            Matches = gaps.Count(cadence.Contains),
            Order = order
        }).Where(x => x.Matches * 3 >= gaps.Length * 2)
          .OrderByDescending(x => x.Matches).ThenBy(x => x.Order).FirstOrDefault();
        if (ranked is null) return null;

        var amounts = rows.Select(x => x.Amount.Value).Order().ToArray();
        var median = amounts.Length % 2 == 1 ? amounts[amounts.Length / 2] :
            (amounts[amounts.Length / 2 - 1] + amounts[amounts.Length / 2]) / 2m;
        var currency = CurrencyCode.Create(group.Key.Currency);
        var minorUnit = 1m;
        for (var i = 0; i < currency.MinorUnits; i++) minorUnit /= 10m;
        var tolerance = Math.Max(median * 0.05m, minorUnit);
        var variable = amounts.Any(amount => Math.Abs(amount - median) > tolerance);
        var confidence = $"{ranked.Matches} of {gaps.Length} calendar gaps fit {ranked.Cadence.Value}; " +
            (variable ? "amounts are variable and shown as a range." : "all amounts fit the 5% or one-minor-unit tolerance.");
        var latest = rows[^1];
        return new(RecurringFingerprint.Create(group.Key.Merchant, group.Key.Currency, ranked.Cadence.Value),
            latest.Merchant ?? group.Key.Merchant, group.Key.Merchant, group.Key.Currency, ranked.Cadence.Value,
            rows.Length, gaps.Length, ranked.Matches, latest.OccurredOn, ranked.Cadence.Next(latest.OccurredOn),
            median, amounts[0], amounts[^1], variable, confidence,
            rows.Select(x => new RecurringEvidence(x.Id, x.OccurredOn, x.Amount.Value, x.Currency.Value)).ToArray());
    }
}
