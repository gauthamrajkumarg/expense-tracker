using ExpenseTracker.Domain.Categories;
using ExpenseTracker.Domain.Common;
using Xunit;

namespace ExpenseTracker.UnitTests.Ledger;

public sealed class CategoryTests
{
    private static readonly OwnerKey Owner = OwnerKey.Create("issuer", "subject");
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-10-06T12:00:00Z");

    [Theory]
    [InlineData("income")]
    [InlineData("expense")]
    public void Personal_categories_keep_owner_and_normalize_names(string type)
    {
        var category = Category.Create(Owner, " groceries ", type, Now);
        Assert.Equal(Owner, category.OwnerKey);
        Assert.Equal("groceries", category.Name);
        Assert.Equal("GROCERIES", category.NormalizedName);
        Assert.False(category.IsSystem);
    }

    [Theory]
    [InlineData("transfer")]
    [InlineData("Expense")]
    public void Unsupported_category_types_are_rejected(string type) =>
        Assert.Throws<DomainValidationException>(() => Category.Create(Owner, "Food", type, Now));

    [Fact]
    public void System_defaults_have_no_owner_and_cannot_be_mutated()
    {
        var category = Category.CreateSystem(Guid.Parse("00000000-0000-0000-0000-000000000001"), "Food", "expense", Now);
        Assert.Null(category.OwnerKey);
        Assert.True(category.IsSystem);
        Assert.Throws<LedgerConflictException>(() => category.Update("Other", "income", 1, Now));
        Assert.Throws<LedgerConflictException>(() => category.Archive(1, Now));
    }

    [Fact]
    public void Category_type_can_change_only_before_it_is_referenced()
    {
        var category = Category.Create(Owner, "Food", "expense", Now);
        var changed = category.Update("Food", "income", 1, Now);
        Assert.Equal("income", changed.Type);
        Assert.Throws<LedgerConflictException>(() => changed.Update("Food", "expense", 2, Now, isReferenced: true));
        Assert.Equal("Salary", changed.Update("Salary", "income", 2, Now, isReferenced: true).Name);
    }

    [Fact]
    public void Category_archive_and_stale_version_are_enforced()
    {
        var category = Category.Create(Owner, "Food", "expense", Now);
        Assert.Throws<LedgerConflictException>(() => category.Update("Other", "expense", 2, Now));
        Assert.Throws<LedgerConflictException>(() => category.Archive(2, Now));
        var archived = category.Archive(1, Now);
        Assert.True(archived.IsArchived);
        Assert.Equal(2, archived.Version);
        Assert.Throws<LedgerConflictException>(() => archived.Update("Other", "expense", 2, Now));
    }

    [Fact]
    public void Category_name_limit_is_enforced() =>
        Assert.Throws<DomainValidationException>(() => Category.Create(Owner, new string('a', 101), "expense", Now));

    [Fact]
    public void Presentation_tokens_are_optional_opaque_trimmed_and_bounded()
    {
        var category = Category.Create(Owner, "Food", "expense", Now, "  custom@icon  ", null);
        Assert.Equal("custom@icon", category.Icon);
        Assert.Null(category.ColorToken);
        Assert.Throws<DomainValidationException>(() => Category.Create(Owner, "Food", "expense", Now, new string('a', 65)));
    }
}
