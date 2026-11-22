using ExpenseTracker.Application.Categories;
using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Ledger;
using ExpenseTracker.Application.Transactions;
using ExpenseTracker.Domain.Accounts;
using ExpenseTracker.Domain.Categories;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Money;
using ExpenseTracker.Domain.Transactions;
using ExpenseTracker.Testing;
using Xunit;

namespace ExpenseTracker.UnitTests.Ledger;

public sealed class ClassificationServiceTests
{
    private static readonly UserIdentity Owner = new("issuer", "owner");
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-21T10:00:00Z");

    [Fact]
    public async Task Update_changes_category_and_tags_and_records_manual_correction()
    {
        var f = await Fixture.Create();

        var updated = await f.Service.UpdateAsync(Owner, f.Transaction.Id,
            new(f.Travel.Id, true, true, 1, "Client trip"), default);

        Assert.Equal(f.Travel.Id, updated.CategoryId);
        Assert.True(updated.IsTaxDeductible);
        Assert.True(updated.IsReimbursable);
        Assert.Equal(TransactionAssignmentSource.Manual, updated.CategoryAssignmentSource);
        Assert.Null(updated.AppliedRuleId);
        Assert.Single(updated.Corrections);
        Assert.Equal(2, updated.Version);
    }

    [Fact]
    public async Task No_op_stale_foreign_and_invalid_note_are_rejected()
    {
        var f = await Fixture.Create();
        await Assert.ThrowsAsync<DomainValidationException>(() => f.Service.UpdateAsync(Owner, f.Transaction.Id,
            new(f.Food.Id, false, false, 1, null), default));
        await Assert.ThrowsAsync<DomainValidationException>(() => f.Service.UpdateAsync(Owner, f.Transaction.Id,
            new(f.Travel.Id, false, false, 1, new string('n', 501)), default));
        await Assert.ThrowsAsync<LedgerNotFoundException>(() => f.Service.UpdateAsync(Owner, f.Transaction.Id,
            new(Guid.NewGuid(), false, false, 1, null), default));

        await f.Service.UpdateAsync(Owner, f.Transaction.Id, new(f.Travel.Id, false, false, 1, null), default);
        await Assert.ThrowsAsync<LedgerConflictException>(() => f.Service.UpdateAsync(Owner, f.Transaction.Id,
            new(f.Food.Id, false, false, 1, null), default));
    }

    [Fact]
    public async Task Corrections_page_newest_first_with_safe_cursor_and_limit()
    {
        var f = await Fixture.Create();
        var first = await f.Service.UpdateAsync(Owner, f.Transaction.Id,
            new(f.Travel.Id, false, false, 1, "first"), default);
        await f.Service.UpdateAsync(Owner, f.Transaction.Id,
            new(f.Travel.Id, true, false, first.Version, "second"), default);

        var page = await f.Service.ListCorrectionsAsync(Owner, f.Transaction.Id, null, 1, default);
        Assert.Equal("second", Assert.Single(page.Items).Note);
        Assert.NotNull(page.NextCursor);
        Assert.Equal("first", Assert.Single((await f.Service.ListCorrectionsAsync(
            Owner, f.Transaction.Id, page.NextCursor, 1, default)).Items).Note);
        await Assert.ThrowsAsync<DomainValidationException>(() => f.Service.ListCorrectionsAsync(
            Owner, f.Transaction.Id, "not-a-cursor", 1, default));
        await Assert.ThrowsAsync<DomainValidationException>(() => f.Service.ListCorrectionsAsync(
            Owner, f.Transaction.Id, null, 51, default));
    }

    [Fact]
    public async Task Only_latest_unreversed_correction_can_be_reversed_and_result_is_manual()
    {
        var f = await Fixture.Create();
        var first = await f.Service.UpdateAsync(Owner, f.Transaction.Id,
            new(f.Travel.Id, true, false, 1, "first"), default);
        var second = await f.Service.UpdateAsync(Owner, f.Transaction.Id,
            new(f.Travel.Id, true, true, first.Version, "second"), default);
        var corrections = second.Corrections;

        await Assert.ThrowsAsync<LedgerConflictException>(() => f.Service.ReverseAsync(Owner, f.Transaction.Id,
            corrections[0].Id, second.Version, null, default));
        var reversed = await f.Service.ReverseAsync(Owner, f.Transaction.Id,
            corrections[^1].Id, second.Version, "undo", default);

        Assert.True(reversed.IsTaxDeductible);
        Assert.False(reversed.IsReimbursable);
        Assert.Equal(TransactionAssignmentSource.Manual, reversed.CategoryAssignmentSource);
        Assert.Null(reversed.AppliedRuleId);
        Assert.Equal(corrections[^1].Id, reversed.Corrections[^1].ReversesCorrectionId);
        await Assert.ThrowsAsync<LedgerConflictException>(() => f.Service.ReverseAsync(Owner, f.Transaction.Id,
            corrections[^1].Id, reversed.Version, null, default));
    }

    private sealed record Fixture(ClassificationService Service, FinancialTransaction Transaction,
        Category Food, Category Travel)
    {
        public static async Task<Fixture> Create()
        {
            var key = OwnerKey.Create(Owner.Issuer, Owner.Subject);
            var accounts = new InMemoryFinancialAccountRepository();
            var categories = new InMemoryCategoryRepository();
            var account = FinancialAccount.Create(key, "Wallet", "cash", CurrencyCode.Create("THB"), MoneyAmount.Create(0), Now);
            var food = Category.Create(key, "Meals", "expense", Now);
            var travel = Category.Create(key, "Travel", "expense", Now);
            await accounts.CreateAsync(Owner, account, default);
            await categories.CreateAsync(Owner, food, default);
            await categories.CreateAsync(Owner, travel, default);
            var repository = new InMemoryTransactionRepository(accounts, categories);
            var transaction = FinancialTransaction.Create(key, account, food, "expense", MoneyAmount.Create(100),
                new(2026, 11, 21), null, Now);
            await repository.CreateAsync(Owner, transaction, default);
            return new(new(repository, categories, new InMemoryLedgerWriteCoordinator(), new FixedTimeProvider(Now)),
                transaction, food, travel);
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
