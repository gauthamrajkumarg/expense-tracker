using ExpenseTracker.Domain.Accounts;
using ExpenseTracker.Domain.Categories;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Money;
using ExpenseTracker.Domain.Organization;
using ExpenseTracker.Domain.Transactions;
using Xunit;

namespace ExpenseTracker.UnitTests.Organization;

public sealed class CategorizationRuleTests
{
    private static readonly OwnerKey Owner = OwnerKey.Create("issuer", "subject");
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-10-27T08:00:00Z");
    private static readonly FinancialAccount Account = FinancialAccount.Create(
        Owner, "Wallet", "cash", CurrencyCode.Create("THB"), MoneyAmount.Create(0), Now);
    private static readonly Category Food = Category.Create(Owner, "Food", "expense", Now);

    [Theory]
    [InlineData("merchant", "Coffee House", "coffee house", null)]
    [InlineData("description", "airport train", null, "Paid AIRPORT TRAIN ticket")]
    public void Contains_matching_is_case_insensitive_and_uses_only_the_selected_field(
        string field, string matchText, string? merchant, string? note)
    {
        var rule = CategorizationRule.Create(Owner, "Travel and coffee", field, matchText,
            "expense", Food, 10, Now);
        var transaction = FinancialTransaction.Create(Owner, Account, Food, "expense",
            MoneyAmount.Create(50), new DateOnly(2026, 10, 27), note, Now, merchant);

        Assert.True(rule.Matches(transaction));
        Assert.Equal(matchText.ToUpperInvariant(), rule.NormalizedMatchText);
        Assert.Equal(Food.Id, rule.CategoryId);
    }

    [Fact]
    public void Direction_and_selected_field_must_both_match()
    {
        var income = Category.Create(Owner, "Salary", "income", Now);
        var rule = CategorizationRule.Create(Owner, "Employer", "merchant", "acme",
            "income", income, 1, Now);
        var expense = FinancialTransaction.Create(Owner, Account, Food, "expense",
            MoneyAmount.Create(10), new DateOnly(2026, 10, 27), "acme", Now, "ACME");

        Assert.False(rule.Matches(expense));
    }

    [Theory]
    [InlineData("account")]
    [InlineData("Merchant")]
    public void Unsupported_match_fields_are_rejected(string field) =>
        Assert.Throws<DomainValidationException>(() => CategorizationRule.Create(
            Owner, "Rule", field, "coffee", "expense", Food, 1, Now));

    [Theory]
    [InlineData(0)]
    [InlineData(1001)]
    public void Priority_outside_one_to_one_thousand_is_rejected(int priority) =>
        Assert.Throws<DomainValidationException>(() => CategorizationRule.Create(
            Owner, "Rule", "merchant", "coffee", "expense", Food, priority, Now));

    [Fact]
    public void Empty_oversized_control_text_and_incompatible_category_are_rejected()
    {
        Assert.Throws<DomainValidationException>(() => CategorizationRule.Create(
            Owner, "Rule", "merchant", " ", "expense", Food, 1, Now));
        Assert.Throws<DomainValidationException>(() => CategorizationRule.Create(
            Owner, "Rule", "merchant", new string('x', 201), "expense", Food, 1, Now));
        Assert.Throws<DomainValidationException>(() => CategorizationRule.Create(
            Owner, "Rule", "merchant", "coffee\nshop", "expense", Food, 1, Now));
        Assert.Throws<DomainValidationException>(() => CategorizationRule.Create(
            Owner, "Rule", "merchant", "salary", "income", Food, 1, Now));
        Assert.Throws<DomainValidationException>(() => CategorizationRule.Create(
            OwnerKey.Create("issuer", "other"), "Rule", "merchant", "coffee", "expense", Food, 1, Now));
    }
}
