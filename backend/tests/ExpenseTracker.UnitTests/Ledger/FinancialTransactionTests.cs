using ExpenseTracker.Domain.Accounts;
using ExpenseTracker.Domain.Categories;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Money;
using ExpenseTracker.Domain.Transactions;
using Xunit;

namespace ExpenseTracker.UnitTests.Ledger;

public sealed class FinancialTransactionTests
{
    private static readonly OwnerKey Owner = OwnerKey.Create("issuer", "subject");
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-10-06T12:00:00Z");
    private static FinancialAccount Account => FinancialAccount.Create(Owner, "Wallet", "cash", CurrencyCode.Create("THB"), MoneyAmount.Create(0), Now);
    private static Category Category => Category.Create(Owner, "Food", "expense", Now);

    [Fact]
    public void Calendar_date_and_exact_amount_survive_update_and_soft_delete()
    {
        var transaction = FinancialTransaction.Create(Owner, Account, Category, "expense", MoneyAmount.Create(12.3400000000000000001m), new DateOnly(2026, 10, 6), " lunch ", Now);
        Assert.Equal("THB", transaction.Currency.Value);
        Assert.Equal(12.3400000000000000001m, transaction.Amount.Value);
        Assert.Equal(new DateOnly(2026, 10, 6), transaction.OccurredOn);
        Assert.Equal("lunch", transaction.Note);
        var updated = transaction.Update(Account, Category, "expense", MoneyAmount.Create(2), new DateOnly(2026, 10, 7), null, 1, Now);
        Assert.Equal(Owner, updated.OwnerKey);
        Assert.Equal(transaction.Id, updated.Id);
        Assert.Equal(transaction.CreatedAt, updated.CreatedAt);
        Assert.Equal(2, updated.Version);
        var deleted = updated.Delete(2, Now);
        Assert.True(deleted.IsDeleted);
        Assert.Equal(3, deleted.Version);
        Assert.Throws<LedgerConflictException>(() => deleted.Delete(3, Now));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Nonpositive_amount_is_rejected(decimal amount) => Assert.Throws<DomainValidationException>(() =>
        FinancialTransaction.Create(Owner, Account, Category, "expense", MoneyAmount.Create(amount), new DateOnly(2026, 10, 6), null, Now));

    [Fact]
    public void Wrong_owner_archived_references_type_and_missing_calendar_date_are_rejected()
    {
        Assert.Throws<DomainValidationException>(() => FinancialTransaction.Create(Owner, Account, Category, "income", MoneyAmount.Create(1), new(2026, 10, 6), null, Now));
        Assert.Throws<DomainValidationException>(() => FinancialTransaction.Create(Owner, Account.Archive(1, Now), Category, "expense", MoneyAmount.Create(1), new(2026, 10, 6), null, Now));
        Assert.Throws<DomainValidationException>(() => FinancialTransaction.Create(Owner, Account, Category.Archive(1, Now), "expense", MoneyAmount.Create(1), new(2026, 10, 6), null, Now));
        Assert.Throws<DomainValidationException>(() => FinancialTransaction.Create(OwnerKey.Create("issuer", "other"), Account, Category, "expense", MoneyAmount.Create(1), new(2026, 10, 6), null, Now));
        Assert.Throws<DomainValidationException>(() => FinancialTransaction.Create(Owner, Account, Category, "expense", MoneyAmount.Create(1), default, null, Now));
    }

    [Fact]
    public void Stale_version_cannot_update_or_delete()
    {
        var transaction = FinancialTransaction.Create(Owner, Account, Category, "expense", MoneyAmount.Create(1), new(2026, 10, 6), null, Now);
        Assert.Throws<LedgerConflictException>(() => transaction.Update(Account, Category, "expense", MoneyAmount.Create(2), new(2026, 10, 6), null, 2, Now));
        Assert.Throws<LedgerConflictException>(() => transaction.Delete(2, Now));
    }

    [Fact]
    public void Explicit_rule_assignment_is_tracked_and_a_later_manual_edit_protects_the_correction()
    {
        var transaction = FinancialTransaction.Create(Owner, Account, Category, "expense", MoneyAmount.Create(1),
            new(2026, 10, 6), null, Now, assignmentSource: "import");
        var ruleId = Guid.NewGuid();

        var categorized = transaction.AssignCategory(Category, ruleId, 1, Now);
        Assert.Equal("rule", categorized.CategoryAssignmentSource);
        Assert.Equal(ruleId, categorized.AppliedRuleId);

        var corrected = categorized.Update(Account, Category, "expense", MoneyAmount.Create(2),
            new(2026, 10, 6), null, 2, Now);
        Assert.Equal("manual", corrected.CategoryAssignmentSource);
        Assert.Equal(ruleId, corrected.AppliedRuleId);
    }
}
