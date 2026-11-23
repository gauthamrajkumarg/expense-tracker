using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Transactions;
using ExpenseTracker.Domain.Accounts;
using ExpenseTracker.Domain.Categories;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Money;
using ExpenseTracker.Domain.Transactions;
using ExpenseTracker.Infrastructure.Persistence.Ledger;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using Xunit;

namespace ExpenseTracker.UnitTests.Ledger;

public sealed class TransactionPersistenceTests
{
    [Fact]
    public void Document_preserves_decimal128_calendar_date_and_deleted_history()
    {
        var owner = OwnerKey.Create("issuer", "owner"); var now = DateTimeOffset.UtcNow;
        var account = FinancialAccount.Create(owner, "Wallet", "cash", CurrencyCode.Create("USD"), MoneyAmount.Create(0), now);
        var category = Category.Create(owner, "Food", "expense", now);
        var transaction = FinancialTransaction.Create(owner, account, category, "expense", MoneyAmount.Create(1.2340000000000000001m), new(2026, 10, 6), null, now).Delete(1, now);
        var bson = TransactionDocument.FromDomain(transaction).ToBsonDocument();
        Assert.Equal(BsonType.Decimal128, bson["amount"].BsonType);
        Assert.Equal("2026-10-06", bson["occurredOn"].AsString);
        var restored = BsonSerializer.Deserialize<TransactionDocument>(bson).ToDomain();
        Assert.Equal(transaction.Amount, restored.Amount); Assert.True(restored.IsDeleted); Assert.Equal(transaction.OwnerKey, restored.OwnerKey);
    }

    [Fact]
    public void Query_filters_include_owner_live_state_and_lexicographic_cursor_keys()
    {
        var owner = new UserIdentity("issuer", "owner");
        var cursor = new TransactionCursor(new(2026, 10, 6), Guid.Parse("00000000-0000-0000-0000-000000000010"));
        var filter = Render(MongoTransactionRepository.ListFilter(owner, new(TransactionType: "expense"), cursor));
        Assert.Equal("issuer", filter["owner.issuer"].AsString); Assert.Equal("owner", filter["owner.subject"].AsString);
        Assert.False(filter["isDeleted"].AsBoolean); Assert.Equal("expense", filter["transactionType"].AsString);
        Assert.Equal("2026-10-06", filter["$or"][0]["occurredOn"]["$lt"].AsString);
        Assert.Equal("00000000-0000-0000-0000-000000000010", filter["$or"][1]["_id"]["$lt"].AsString);
        var update = Render(MongoTransactionRepository.UpdateFilter(owner, cursor.Id, 7));
        Assert.Equal(7, update["version"].AsInt64); Assert.False(update["isDeleted"].AsBoolean);
    }

    [Fact]
    public void Document_preserves_rule_assignment_and_legacy_rows_default_to_manual()
    {
        var owner = OwnerKey.Create("issuer", "owner"); var now = DateTimeOffset.UtcNow;
        var account = FinancialAccount.Create(owner, "Wallet", "cash", CurrencyCode.Create("USD"), MoneyAmount.Create(0), now);
        var category = Category.Create(owner, "Food", "expense", now);
        var fallback = Category.CreateSystem(Guid.Parse("00000000-0000-0000-0000-000000000004"), "Other expense", "expense", now);
        var ruleId = Guid.NewGuid();
        var transaction = FinancialTransaction.Create(owner, account, fallback, "expense", MoneyAmount.Create(1),
            new(2026, 10, 27), null, now, assignmentSource: TransactionAssignmentSource.Uncategorized)
            .ApplyClassification(category, true, false, TransactionAssignmentSource.Rule, ruleId,
                "rule_applied", null, 1, now);

        var bson = TransactionDocument.FromDomain(transaction).ToBsonDocument();
        var restored = BsonSerializer.Deserialize<TransactionDocument>(bson).ToDomain();
        Assert.Equal("rule", restored.CategoryAssignmentSource);
        Assert.Equal(ruleId, restored.AppliedRuleId);
        Assert.True(restored.IsTaxDeductible);
        Assert.Single(restored.Corrections);

        bson.Remove("categoryAssignmentSource");
        bson.Remove("appliedRuleId");
        bson.Remove("isTaxDeductible");
        bson.Remove("isReimbursable");
        bson.Remove("classificationCorrections");
        var legacy = BsonSerializer.Deserialize<TransactionDocument>(bson).ToDomain();
        Assert.Equal("manual", legacy.CategoryAssignmentSource);
        Assert.Null(legacy.AppliedRuleId);
    }

    private static BsonDocument Render(FilterDefinition<TransactionDocument> filter) =>
        filter.Render(new RenderArgs<TransactionDocument>(BsonSerializer.SerializerRegistry.GetSerializer<TransactionDocument>(), BsonSerializer.SerializerRegistry));
}
