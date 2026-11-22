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
    private static Category OtherExpense => Category.CreateSystem(
        Guid.Parse("00000000-0000-0000-0000-000000000004"), "Other expense", "expense", Now);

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
    public void New_transactions_default_to_manual_classification_without_tags_or_history()
    {
        var transaction = FinancialTransaction.Create(Owner, Account, Category, "expense", MoneyAmount.Create(1),
            new(2026, 10, 6), null, Now);

        Assert.Equal(TransactionAssignmentSource.Manual, transaction.CategoryAssignmentSource);
        Assert.False(transaction.IsTaxDeductible);
        Assert.False(transaction.IsReimbursable);
        Assert.Empty(transaction.Corrections);

        var fallbackChosenManually = FinancialTransaction.Create(Owner, Account, OtherExpense, "expense",
            MoneyAmount.Create(1), new(2026, 10, 6), null, Now);
        Assert.Equal(TransactionAssignmentSource.Manual, fallbackChosenManually.CategoryAssignmentSource);
    }

    [Fact]
    public void Uncategorized_provenance_requires_the_matching_system_fallback_category()
    {
        var transaction = FinancialTransaction.Create(Owner, Account, OtherExpense, "expense", MoneyAmount.Create(1),
            new(2026, 10, 6), null, Now, assignmentSource: TransactionAssignmentSource.Uncategorized);

        Assert.Equal(TransactionAssignmentSource.Uncategorized, transaction.CategoryAssignmentSource);
        Assert.Throws<DomainValidationException>(() => FinancialTransaction.Create(Owner, Account, Category, "expense",
            MoneyAmount.Create(1), new(2026, 10, 6), null, Now,
            assignmentSource: TransactionAssignmentSource.Uncategorized));
    }

    [Theory]
    [InlineData(TransactionAssignmentSource.Manual)]
    [InlineData(TransactionAssignmentSource.Import)]
    public void Rules_cannot_overwrite_protected_classifications(string source)
    {
        var transaction = FinancialTransaction.Create(Owner, Account, Category, "expense", MoneyAmount.Create(1),
            new(2026, 10, 6), null, Now, assignmentSource: source);

        Assert.Throws<LedgerConflictException>(() => transaction.ApplyClassification(Category, false, false,
            TransactionAssignmentSource.Rule, Guid.NewGuid(), "rule_applied", null, 1, Now));
    }

    [Theory]
    [InlineData(TransactionAssignmentSource.Uncategorized)]
    [InlineData(TransactionAssignmentSource.Rule)]
    public void Rules_can_classify_only_unprotected_transactions(string source)
    {
        var ruleId = Guid.NewGuid();
        var transaction = FinancialTransaction.Create(Owner, Account,
            source == TransactionAssignmentSource.Uncategorized ? OtherExpense : Category,
            "expense", MoneyAmount.Create(1), new(2026, 10, 6), null, Now,
            assignmentSource: source, appliedRuleId: source == TransactionAssignmentSource.Rule ? Guid.NewGuid() : null);

        var classified = transaction.ApplyClassification(Category, true, false,
            TransactionAssignmentSource.Rule, ruleId, "rule_applied", null, 1, Now);

        Assert.Equal(TransactionAssignmentSource.Rule, classified.CategoryAssignmentSource);
        Assert.Equal(ruleId, classified.AppliedRuleId);
        Assert.True(classified.IsTaxDeductible);
        Assert.Equal(2, classified.Version);
        Assert.Single(classified.Corrections);
    }

    [Fact]
    public void Manual_classification_appends_a_bounded_audit_entry_and_clears_the_rule_marker()
    {
        var ruleId = Guid.NewGuid();
        var transaction = FinancialTransaction.Create(Owner, Account, Category, "expense", MoneyAmount.Create(1),
            new(2026, 10, 6), null, Now, assignmentSource: TransactionAssignmentSource.Rule, appliedRuleId: ruleId);

        var corrected = transaction.ApplyClassification(Category, true, true, TransactionAssignmentSource.Manual,
            null, "user_correction", "Business lunch", 1, Now);

        Assert.Equal(TransactionAssignmentSource.Manual, corrected.CategoryAssignmentSource);
        Assert.Null(corrected.AppliedRuleId);
        Assert.True(corrected.IsTaxDeductible);
        Assert.True(corrected.IsReimbursable);
        var audit = Assert.Single(corrected.Corrections);
        Assert.Equal(ruleId, audit.PreviousAppliedRuleId);
        Assert.Equal("user_correction", audit.ReasonCode);
        Assert.Equal("Business lunch", audit.Note);
        Assert.Equal(1, audit.PreviousVersion);
        Assert.Equal(2, audit.NewVersion);
    }

    [Fact]
    public void Classification_history_keeps_only_the_latest_one_hundred_entries()
    {
        var transaction = FinancialTransaction.Create(Owner, Account, Category, "expense", MoneyAmount.Create(1),
            new(2026, 10, 6), null, Now);

        for (var index = 0; index < 101; index++)
            transaction = transaction.ApplyClassification(Category, index % 2 == 0, false,
                TransactionAssignmentSource.Manual, null, "user_correction", $"change-{index}",
                transaction.Version, Now.AddMinutes(index));

        Assert.Equal(100, transaction.Corrections.Count);
        Assert.Equal("change-1", transaction.Corrections[0].Note);
        Assert.Equal("change-100", transaction.Corrections[^1].Note);
    }

    [Fact]
    public void A_general_manual_edit_clears_an_old_rule_marker()
    {
        var transaction = FinancialTransaction.Create(Owner, Account, Category, "expense", MoneyAmount.Create(1),
            new(2026, 10, 6), null, Now, assignmentSource: TransactionAssignmentSource.Rule,
            appliedRuleId: Guid.NewGuid());

        var corrected = transaction.Update(Account, Category, "expense", MoneyAmount.Create(2),
            new(2026, 10, 6), null, 1, Now);
        Assert.Equal(TransactionAssignmentSource.Manual, corrected.CategoryAssignmentSource);
        Assert.Null(corrected.AppliedRuleId);
    }
}
