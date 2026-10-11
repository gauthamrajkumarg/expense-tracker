using ExpenseTracker.Application.Categories;
using ExpenseTracker.Application.Identity;
using ExpenseTracker.Domain.Accounts;
using ExpenseTracker.Domain.Categories;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Money;
using ExpenseTracker.Infrastructure.Persistence.Ledger;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using Xunit;

namespace ExpenseTracker.UnitTests.Ledger;

public sealed class LedgerPersistenceTests
{
    [Fact]
    public void Account_document_preserves_decimal128_money_and_archive()
    {
        var now = DateTimeOffset.Parse("2026-10-06T12:00:00.123Z");
        var account = FinancialAccount.Create(OwnerKey.Create("Issuer", " subject "), "Wallet", "bank",
            CurrencyCode.Create("THB"), MoneyAmount.Create(-12.3400000000000000001m), now).Archive(1, now);
        var bson = FinancialAccountDocument.FromDomain(account).ToBsonDocument();
        Assert.Equal(BsonType.Decimal128, bson["openingBalance"].BsonType);
        Assert.Equal("archived", bson["status"].AsString);
        Assert.Equal(account, BsonSerializer.Deserialize<FinancialAccountDocument>(bson).ToDomain());
    }

    [Fact]
    public void Personal_and_system_categories_roundtrip_without_inventing_owners()
    {
        var personal = Category.Create(OwnerKey.Create("Issuer", " subject "), "Food", "expense",
            DateTimeOffset.Parse("2026-10-06T12:00:00.123Z"), "custom@icon", null);
        foreach (var category in new[] { personal, SystemCategories.All[0] })
        {
            var bson = CategoryDocument.FromDomain(category).ToBsonDocument();
            Assert.Equal(category, BsonSerializer.Deserialize<CategoryDocument>(bson).ToDomain());
            if (category.IsSystem) Assert.Equal(BsonType.Null, bson["owner"].BsonType);
            else Assert.Equal(" subject ", bson["owner"]["subject"].AsString);
        }
    }

    [Fact]
    public void Mongo_mutations_require_exact_owner_id_and_expected_version()
    {
        var owner = new UserIdentity("Issuer", " subject ");
        var id = Guid.Parse("00000000-0000-0000-0000-000000000123");
        var account = MongoFinancialAccountRepository.UpdateFilter(owner, id, 7)
            .Render(Render<FinancialAccountDocument>());
        var category = MongoCategoryRepository.UpdateFilter(owner, id, 7).Render(Render<CategoryDocument>());
        foreach (var filter in new[] { account, category })
        {
            Assert.Equal("Issuer", filter["owner"]["issuer"].AsString);
            Assert.Equal(" subject ", filter["owner"]["subject"].AsString);
            Assert.Equal(id.ToString("D"), filter["_id"].AsString);
            Assert.Equal(7, filter["version"].AsInt64);
        }
    }

    [Fact]
    public void Category_visibility_is_owned_or_ownerless_and_never_unscoped()
    {
        var filter = MongoCategoryRepository.VisibleFilter(new UserIdentity("Issuer", "subject")).Render(Render<CategoryDocument>());
        var clauses = filter["$or"].AsBsonArray;
        Assert.Equal("Issuer", clauses[0]["owner"]["issuer"].AsString);
        Assert.Equal("subject", clauses[0]["owner"]["subject"].AsString);
        Assert.Equal(BsonType.Null, clauses[1]["owner"].BsonType);
    }

    [Fact]
    public void Ledger_name_indexes_enforce_unique_active_names_under_simple_collation()
    {
        var accountIndex = LedgerIndexes.AccountIndexes()[0];
        Assert.True(accountIndex.Options.Unique);
        Assert.Equal("simple", accountIndex.Options.Collation!.Locale);
        Assert.Equal("active", accountIndex.Options.PartialFilterExpression!.Render(Render<FinancialAccountDocument>())["status"].AsString);
        var accountKeys = accountIndex.Keys.Render(Render<FinancialAccountDocument>());
        Assert.True(accountKeys.Contains("owner.issuer"));
        Assert.True(accountKeys.Contains("owner.subject"));
        Assert.True(accountKeys.Contains("normalizedName"));
        var categoryIndex = LedgerIndexes.CategoryIndexes()[0];
        Assert.True(categoryIndex.Options.Unique);
        var categoryKeys = categoryIndex.Keys.Render(Render<CategoryDocument>());
        Assert.True(categoryKeys.Contains("transactionType"));
        Assert.True(categoryKeys.Contains("owner.issuer"));
        Assert.True(categoryKeys.Contains("owner.subject"));
        Assert.True(categoryKeys.Contains("normalizedName"));
    }

    private static RenderArgs<T> Render<T>() => new(BsonSerializer.SerializerRegistry.GetSerializer<T>(), BsonSerializer.SerializerRegistry);
}
