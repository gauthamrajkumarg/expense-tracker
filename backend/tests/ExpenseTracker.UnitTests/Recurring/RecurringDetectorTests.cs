using ExpenseTracker.Application.Recurring;
using ExpenseTracker.Domain.Accounts;
using ExpenseTracker.Domain.Categories;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Money;
using ExpenseTracker.Domain.Recurring;
using ExpenseTracker.Domain.Transactions;
using Xunit;

namespace ExpenseTracker.UnitTests.Recurring;

public sealed class RecurringDetectorTests
{
    [Theory]
    [InlineData(RecurringCadence.Weekly, 6, true)]
    [InlineData(RecurringCadence.Weekly, 8, true)]
    [InlineData(RecurringCadence.Weekly, 5, false)]
    [InlineData(RecurringCadence.Weekly, 9, false)]
    [InlineData(RecurringCadence.Monthly, 26, true)]
    [InlineData(RecurringCadence.Monthly, 35, true)]
    [InlineData(RecurringCadence.Monthly, 25, false)]
    [InlineData(RecurringCadence.Monthly, 36, false)]
    [InlineData(RecurringCadence.Quarterly, 80, true)]
    [InlineData(RecurringCadence.Quarterly, 100, true)]
    [InlineData(RecurringCadence.Quarterly, 79, false)]
    [InlineData(RecurringCadence.Quarterly, 101, false)]
    [InlineData(RecurringCadence.Yearly, 350, true)]
    [InlineData(RecurringCadence.Yearly, 380, true)]
    [InlineData(RecurringCadence.Yearly, 349, false)]
    [InlineData(RecurringCadence.Yearly, 381, false)]
    public void Cadence_windows_have_inclusive_deterministic_boundaries(string cadence, int days, bool expected) =>
        Assert.Equal(expected, RecurringCadence.Create(cadence).Contains(days));

    [Fact]
    public void Fingerprint_is_stable_versioned_owner_independent_and_validates_input()
    {
        var first = RecurringFingerprint.Create("COFFEE CLUB", "THB", RecurringCadence.Monthly);
        var second = RecurringFingerprint.Create("COFFEE CLUB", "THB", RecurringCadence.Monthly);
        Assert.Equal(first, second);
        Assert.Matches("^v1_[0-9a-f]{64}$", first);
        Assert.NotEqual(first, RecurringFingerprint.Create("COFFEE CLUB", "USD", RecurringCadence.Monthly));
        Assert.ThrowsAny<Exception>(() => RecurringFingerprint.Create("COFFEE CLUB", "THB", "sometimes"));
        Assert.ThrowsAny<Exception>(() => RecurringFingerprint.Create("", "THB", RecurringCadence.Monthly));
    }

    [Fact]
    public void Detector_requires_three_owned_live_expenses_and_separates_currency()
    {
        var rows = new[]
        {
            Tx("2026-01-01", 10, "THB"), Tx("2026-02-01", 10, "THB"), Tx("2026-03-01", 10, "THB"),
            Tx("2026-01-01", 10, "USD"), Tx("2026-02-01", 10, "USD"),
            Tx("2026-02-01", 10, "THB", merchant: null), Tx("2026-02-01", 10, "THB", type: "income"),
            Tx("2026-04-01", 10, "THB").Delete(1, Now)
        };

        var candidate = Assert.Single(RecurringDetector.Detect(rows));
        Assert.Equal("THB", candidate.Currency);
        Assert.Equal(3, candidate.OccurrenceCount);
        Assert.Equal(RecurringCadence.Monthly, candidate.Cadence);
    }

    [Fact]
    public void Detector_accepts_two_thirds_of_gaps_and_orders_evidence()
    {
        var rows = new[] { Tx("2026-01-01", 10), Tx("2026-02-01", 10), Tx("2026-03-03", 10), Tx("2026-05-20", 10) };
        var candidate = Assert.Single(RecurringDetector.Detect(rows));
        Assert.Equal(2, candidate.MatchingGapCount);
        Assert.Equal(3, candidate.GapCount);
        Assert.Equal(rows.Select(x => x.OccurredOn).Order().ToArray(), candidate.Evidence.Select(x => x.OccurredOn).ToArray());
        Assert.Contains("2 of 3", candidate.ConfidenceExplanation);
    }

    [Fact]
    public void Stable_and_variable_amounts_use_currency_minor_units_median_range_and_next_date()
    {
        var stable = Assert.Single(RecurringDetector.Detect([
            Tx("2024-02-29", 10.00m, "USD", "Leap plan"), Tx("2025-02-28", 10.01m, "USD", "Leap plan"),
            Tx("2026-02-28", 10.50m, "USD", "Leap plan")
        ]));
        Assert.False(stable.IsVariableAmount);
        Assert.Equal(10.01m, stable.MedianAmount);
        Assert.Equal(new DateOnly(2027, 2, 28), stable.NextExpectedDate);

        var variable = Assert.Single(RecurringDetector.Detect([
            Tx("2026-01-01", 80, merchant: "Power"), Tx("2026-02-01", 100, merchant: "Power"),
            Tx("2026-03-01", 140, merchant: "Power")
        ]));
        Assert.True(variable.IsVariableAmount);
        Assert.Equal(80m, variable.MinimumAmount);
        Assert.Equal(140m, variable.MaximumAmount);
        Assert.Contains("variable", variable.ConfidenceExplanation);
    }

    private static readonly OwnerKey Owner = OwnerKey.Create("issuer", "owner");
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-21T00:00:00Z");
    private static FinancialTransaction Tx(string date, decimal amount, string currency = "THB",
        string? merchant = "Coffee Club", string type = "expense")
    {
        var account = FinancialAccount.Create(Owner, currency, "bank", CurrencyCode.Create(currency), MoneyAmount.Create(0), Now);
        var category = Category.Create(Owner, type, type, Now);
        return FinancialTransaction.Create(Owner, account, category, type, MoneyAmount.Create(amount),
            DateOnly.Parse(date), null, Now, merchant);
    }
}
