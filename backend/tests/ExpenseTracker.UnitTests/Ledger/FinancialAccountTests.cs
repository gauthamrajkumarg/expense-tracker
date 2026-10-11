using ExpenseTracker.Domain.Accounts;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Money;
using Xunit;

namespace ExpenseTracker.UnitTests.Ledger;

public sealed class FinancialAccountTests
{
    private static readonly OwnerKey Owner = OwnerKey.Create("issuer", "subject");
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-10-06T12:00:00Z");

    [Theory]
    [InlineData("cash")]
    [InlineData("bank")]
    public void Valid_account_types_preserve_signed_opening_balance(string type)
    {
        var account = FinancialAccount.Create(Owner, " Wallet ", type, CurrencyCode.Create("USD"), MoneyAmount.Create(-12.34m), Now);
        Assert.Equal("Wallet", account.Name);
        Assert.Equal(type, account.Type);
        Assert.Equal(-12.34m, account.OpeningBalance.Value);
        Assert.Equal(1, account.Version);
    }

    [Theory]
    [InlineData("credit")]
    [InlineData("Cash")]
    [InlineData("")]
    public void Unsupported_account_type_is_rejected(string type) =>
        Assert.Throws<DomainValidationException>(() => FinancialAccount.Create(Owner, "Wallet", type, CurrencyCode.Create("USD"), MoneyAmount.Create(0), Now));

    [Fact]
    public void Update_preserves_opening_balance_and_normalizes_uniqueness_key()
    {
        var account = FinancialAccount.Create(Owner, " Wallet ", "cash", CurrencyCode.Create("USD"), MoneyAmount.Create(12.34m), Now);
        var updated = account.Update(" savings ", 1, Now.AddMinutes(1));
        Assert.Equal("savings", updated.Name);
        Assert.Equal("SAVINGS", updated.NormalizedName);
        Assert.Equal(12.34m, updated.OpeningBalance.Value);
        Assert.Equal(account.CreatedAt, updated.CreatedAt);
        Assert.Equal(2, updated.Version);
        Assert.Equal("Wallet", account.Name);
    }

    [Fact]
    public void Archive_retains_the_resource_and_rejects_further_mutation()
    {
        var account = FinancialAccount.Create(Owner, "Wallet", "cash", CurrencyCode.Create("USD"), MoneyAmount.Create(0), Now);
        var archived = account.Archive(1, Now.AddMinutes(1));
        Assert.True(archived.IsArchived);
        Assert.Equal(account.Id, archived.Id);
        Assert.Equal(2, archived.Version);
        Assert.Throws<LedgerConflictException>(() => archived.Update("Other", 2, Now));
    }

    [Fact]
    public void Stale_account_version_is_rejected()
    {
        var account = FinancialAccount.Create(Owner, "Wallet", "cash", CurrencyCode.Create("USD"), MoneyAmount.Create(0), Now);
        Assert.Throws<LedgerConflictException>(() => account.Update("Other", 2, Now));
        Assert.Throws<LedgerConflictException>(() => account.Archive(2, Now));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void Empty_account_names_are_rejected(string name) =>
        Assert.Throws<DomainValidationException>(() => FinancialAccount.Create(Owner, name, "bank", CurrencyCode.Create("USD"), MoneyAmount.Create(0), Now));

    [Fact]
    public void Account_name_limit_is_enforced() =>
        Assert.Throws<DomainValidationException>(() => FinancialAccount.Create(Owner, new string('a', 101), "bank", CurrencyCode.Create("USD"), MoneyAmount.Create(0), Now));
}
