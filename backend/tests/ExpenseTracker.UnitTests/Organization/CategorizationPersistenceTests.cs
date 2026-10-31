using ExpenseTracker.Application.Identity;
using ExpenseTracker.Domain.Categories;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Organization;
using ExpenseTracker.Infrastructure.Persistence.Ledger;
using ExpenseTracker.Infrastructure.Persistence.Organization;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using Xunit;

namespace ExpenseTracker.UnitTests.Organization;

public sealed class CategorizationPersistenceTests
{
    [Fact]
    public void Rule_document_round_trips_and_filters_require_exact_owner()
    {
        var now = DateTimeOffset.Parse("2026-10-27T09:00:00Z");
        var owner = OwnerKey.Create("issuer", "Owner");
        var category = Category.Create(owner, "Food", "expense", now);
        var rule = CategorizationRule.Create(owner, "Coffee", "merchant", "coffee", "expense", category, 4, now);
        var restored = CategorizationRuleDocument.FromDomain(rule).ToDomain();
        Assert.Equal(rule, restored);

        var filter = MongoCategorizationRepository.RuleOwnerFilter(new UserIdentity("issuer", "Owner"));
        var bson = filter.Render(new RenderArgs<CategorizationRuleDocument>(
            BsonSerializer.SerializerRegistry.GetSerializer<CategorizationRuleDocument>(), BsonSerializer.SerializerRegistry));
        Assert.Equal("issuer", bson["owner.issuer"].AsString);
        Assert.Equal("Owner", bson["owner.subject"].AsString);
    }

    [Fact]
    public void Assignment_filter_is_owner_version_and_live_scoped()
    {
        var id = Guid.NewGuid();
        var filter = MongoCategorizationRepository.AssignmentFilter(new UserIdentity("issuer", "owner"), id, 7);
        var bson = filter.Render(new RenderArgs<TransactionDocument>(
            BsonSerializer.SerializerRegistry.GetSerializer<TransactionDocument>(), BsonSerializer.SerializerRegistry));
        Assert.Equal("issuer", bson["owner.issuer"].AsString);
        Assert.Equal("owner", bson["owner.subject"].AsString);
        Assert.Equal(id.ToString("D"), bson["_id"].AsString);
        Assert.Equal(7, bson["version"].AsInt64);
        Assert.False(bson["isDeleted"].AsBoolean);
    }

    [Fact]
    public void Rule_index_is_exact_owner_priority_name_unique()
    {
        var index = LedgerIndexes.CategorizationRuleIndex();
        Assert.True(index.Options.Unique);
        Assert.Equal("categorization_rule_owner_priority_name", index.Options.Name);
        Assert.Equal(MongoDB.Driver.Collation.Simple, index.Options.Collation);
    }
}
