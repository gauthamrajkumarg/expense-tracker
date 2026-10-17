using ExpenseTracker.Application.Identity;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Money;
using ExpenseTracker.Domain.Profiles;
using ExpenseTracker.Infrastructure.Persistence.Profiles;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using Xunit;

namespace ExpenseTracker.UnitTests.Profiles;

public sealed class UserProfilePersistenceTests
{
    [Fact]
    public void UserProfile_document_roundtrips_incomplete_bootstrap()
    {
        var now = DateTimeOffset.Parse("2026-10-06T12:00:00.123Z");
        var profile = UserProfile.Bootstrap(OwnerKey.Create("issuer-a", "subject-a"), now);

        var bson = UserProfileDocument.FromDomain(profile).ToBsonDocument();
        var restored = BsonSerializer.Deserialize<UserProfileDocument>(bson).ToDomain();

        Assert.Equal(profile, restored);
        Assert.Equal("issuer-a", bson["_id"]["issuer"].AsString);
        Assert.Equal("subject-a", bson["_id"]["subject"].AsString);
        Assert.Equal(BsonType.Null, bson["homeCurrency"].BsonType);
        Assert.Equal(BsonType.Int64, bson["version"].BsonType);
    }

    [Fact]
    public void UserProfile_document_roundtrips_completed_profile_and_optional_email()
    {
        var now = DateTimeOffset.Parse("2026-10-06T12:00:00.123Z");
        var profile = UserProfile.Bootstrap(OwnerKey.Create("issuer", "subject"), now, "metadata@example.test")
            .Update("Name", CurrencyCode.Create("THB"), now.AddMinutes(1));

        var restored = BsonSerializer.Deserialize<UserProfileDocument>(
            UserProfileDocument.FromDomain(profile).ToBsonDocument()).ToDomain();

        Assert.Equal(profile, restored);
        Assert.Equal(2, restored.Version);
        Assert.Equal("metadata@example.test", restored.Email);
    }

    [Fact]
    public void UserProfile_mongo_owner_filter_uses_exact_issuer_and_subject()
    {
        var serializer = BsonSerializer.SerializerRegistry.GetSerializer<UserProfileDocument>();
        var render = new RenderArgs<UserProfileDocument>(serializer, BsonSerializer.SerializerRegistry);
        var filter = MongoUserProfileRepository.OwnerFilter(new UserIdentity("https://issuer.test/", " subject ")).Render(render);
        var otherIssuer = MongoUserProfileRepository.OwnerFilter(new UserIdentity("https://issuer.test", " subject ")).Render(render);
        var otherSubject = MongoUserProfileRepository.OwnerFilter(new UserIdentity("https://issuer.test/", "subject")).Render(render);

        Assert.Equal("https://issuer.test/", filter["_id"]["issuer"].AsString);
        Assert.Equal(" subject ", filter["_id"]["subject"].AsString);
        Assert.NotEqual(filter, otherIssuer);
        Assert.NotEqual(filter, otherSubject);
        Assert.False(filter.Contains("email"));
    }

    [Fact]
    public void UserProfile_mongo_update_filter_requires_owner_id_and_expected_version()
    {
        var serializer = BsonSerializer.SerializerRegistry.GetSerializer<UserProfileDocument>();
        var render = new RenderArgs<UserProfileDocument>(serializer, BsonSerializer.SerializerRegistry);
        var id = Guid.Parse("e8cdc311-078d-44eb-a27f-37edc155565b");

        var filter = MongoUserProfileRepository.UpdateFilter(new UserIdentity("issuer", "subject"), id, 7).Render(render);

        Assert.Equal("issuer", filter["_id"]["issuer"].AsString);
        Assert.Equal("subject", filter["_id"]["subject"].AsString);
        Assert.Equal("e8cdc311-078d-44eb-a27f-37edc155565b", filter["profileId"].AsString);
        Assert.Equal(7, filter["version"].AsInt64);
    }
}
