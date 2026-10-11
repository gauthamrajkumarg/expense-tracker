using ExpenseTracker.Application.Accounts;
using ExpenseTracker.Application.Categories;
using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Ledger;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Testing;
using Xunit;

namespace ExpenseTracker.UnitTests.Ledger;

public sealed class LedgerServiceTests
{
    private static readonly UserIdentity Owner = new("issuer", "subject");
    private static readonly UserIdentity Other = new("issuer-other", "subject");

    [Fact]
    public async Task Account_service_uses_clock_and_never_exposes_other_issuer_resources()
    {
        var clock = new FixedClock();
        var service = new FinancialAccountService(new InMemoryFinancialAccountRepository(), clock, new InMemoryLedgerWriteCoordinator());
        var created = await service.CreateAsync(Owner, new(" Wallet ", "cash", "usd", "-1.0000000000000000001"), default);
        Assert.Equal(clock.GetUtcNow(), created.CreatedAt);
        Assert.Equal(-1.0000000000000000001m, created.OpeningBalance.Value);
        await Assert.ThrowsAsync<LedgerNotFoundException>(() => service.GetAsync(Other, created.Id, default));
        Assert.Empty(await service.ListAsync(Other, false, default));
        await Assert.ThrowsAsync<LedgerNotFoundException>(() => service.UpdateAsync(Other, created.Id, new("Changed", 1), default));
        await Assert.ThrowsAsync<LedgerNotFoundException>(() => service.ArchiveAsync(Other, created.Id, 1, default));
    }

    [Fact]
    public async Task Category_service_checks_authoritative_usage_before_type_changes()
    {
        var usage = new ReferencedCategoryUsage(Owner);
        var service = new CategoryService(new InMemoryCategoryRepository(), usage, new FixedClock(), new InMemoryLedgerWriteCoordinator());
        var created = await service.CreateAsync(Owner, new("Food", "expense"), default);
        await Assert.ThrowsAsync<LedgerConflictException>(() => service.UpdateAsync(Owner, created.Id, new("Food", "income", 1), default));
        var current = await service.GetAsync(Owner, created.Id, default);
        Assert.Equal("expense", current.Type);
        Assert.Equal(1, current.Version);
        var renamed = await service.UpdateAsync(Owner, created.Id, new("Groceries", "expense", 1), default);
        Assert.Equal("Groceries", renamed.Name);
    }

    [Theory]
    [InlineData("0.00000000000000000000000000001")]
    [InlineData("12.34000000000000000000000000001")]
    public async Task Opening_balances_that_would_round_are_rejected(string openingBalance)
    {
        var service = new FinancialAccountService(new InMemoryFinancialAccountRepository(), new FixedClock(), new InMemoryLedgerWriteCoordinator());
        await Assert.ThrowsAsync<DomainValidationException>(() => service.CreateAsync(Owner,
            new("Wallet", "cash", "USD", openingBalance), default));
        Assert.Empty(await service.ListAsync(Owner, false, default));
    }

    [Fact]
    public async Task Category_updates_and_archive_are_owner_scoped()
    {
        var service = new CategoryService(new InMemoryCategoryRepository(), new ReferencedCategoryUsage(Owner), new FixedClock(), new InMemoryLedgerWriteCoordinator());
        var created = await service.CreateAsync(Owner, new("Food", "expense"), default);
        await Assert.ThrowsAsync<LedgerNotFoundException>(() => service.GetAsync(Other, created.Id, default));
        await Assert.ThrowsAsync<LedgerNotFoundException>(() => service.UpdateAsync(Other, created.Id, new("Other", "income", 1), default));
        await Assert.ThrowsAsync<LedgerNotFoundException>(() => service.ArchiveAsync(Other, created.Id, 1, default));
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.Parse("2026-10-06T12:00:00.123Z");
    }

    private sealed class ReferencedCategoryUsage(UserIdentity expectedOwner) : ICategoryUsage
    {
        public Task<bool> IsReferencedAsync(UserIdentity owner, Guid categoryId, CancellationToken cancellationToken)
        {
            if (owner != expectedOwner) throw new InvalidOperationException("Owner was not forwarded.");
            return Task.FromResult(true);
        }
    }
}
