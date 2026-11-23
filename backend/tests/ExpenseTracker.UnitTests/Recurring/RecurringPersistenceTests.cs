using ExpenseTracker.Application.Identity;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Recurring;
using ExpenseTracker.Infrastructure.Persistence.Ledger;
using ExpenseTracker.Infrastructure.Persistence.Recurring;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using Xunit;

namespace ExpenseTracker.UnitTests.Recurring;

public sealed class RecurringPersistenceTests
{
    [Fact]
    public void Decision_round_trips_and_owner_filter_and_unique_index_are_exact()
    {
        var now = DateTimeOffset.Parse("2026-11-21T00:00:00Z");
        var value = RecurringDecision.Create(OwnerKey.Create("issuer", "Owner"), "v1_" + new string('a', 64),
            "confirmed", "Plan", RecurringCadence.Monthly, now);
        var restored = RecurringDecisionDocument.FromDomain(value).ToDomain();
        Assert.Equal(value.Id, restored.Id);
        Assert.Equal(value.OwnerKey, restored.OwnerKey);
        Assert.Equal(value.Fingerprint, restored.Fingerprint);
        Assert.Equal(value.State, restored.State);
        Assert.Equal(value.DisplayName, restored.DisplayName);
        Assert.Equal(value.CorrectedCadence, restored.CorrectedCadence);
        Assert.Equal(value.Version, restored.Version);
        Assert.Equal(value.Events, restored.Events);
        var filter = MongoRecurringRepository.OwnerFilter(new UserIdentity("issuer", "Owner"));
        var bson = filter.Render(new RenderArgs<RecurringDecisionDocument>(
            BsonSerializer.SerializerRegistry.GetSerializer<RecurringDecisionDocument>(), BsonSerializer.SerializerRegistry));
        Assert.Equal("issuer", bson["owner.issuer"].AsString);
        Assert.Equal("Owner", bson["owner.subject"].AsString);
        var index = LedgerIndexes.RecurringDecisionIndex();
        Assert.True(index.Options.Unique);
        Assert.Equal("recurring_decision_owner_fingerprint", index.Options.Name);
        Assert.Equal(Collation.Simple, index.Options.Collation);
    }
}
