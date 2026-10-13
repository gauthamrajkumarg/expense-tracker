using ExpenseTracker.Infrastructure.Persistence;
using MongoDB.Bson;
using Xunit;

namespace ExpenseTracker.UnitTests.Persistence;

public sealed class MongoDbReadinessTests
{
    [Fact]
    public async Task StandaloneServerIsNotReadyForTransactionalLedgerWrites()
    {
        var readiness = new MongoDbReadiness(_ => Task.FromResult(new BsonDocument
        {
            { "isWritablePrimary", true },
            { "maxWireVersion", 21 },
            { "logicalSessionTimeoutMinutes", 30 }
        }));

        Assert.False(await readiness.CheckAsync(default));
    }

    [Theory]
    [InlineData(false, 21, true)]
    [InlineData(true, 6, true)]
    [InlineData(true, 21, false)]
    public async Task ReplicaSetWithoutTransactionPrerequisiteIsNotReady(
        bool isWritablePrimary,
        int maxWireVersion,
        bool hasLogicalSessions)
    {
        var hello = new BsonDocument
        {
            { "setName", "rs0" },
            { "isWritablePrimary", isWritablePrimary },
            { "maxWireVersion", maxWireVersion }
        };
        if (hasLogicalSessions)
        {
            hello.Add("logicalSessionTimeoutMinutes", 30);
        }

        var readiness = new MongoDbReadiness(_ => Task.FromResult(hello));

        Assert.False(await readiness.CheckAsync(default));
    }

    [Fact]
    public async Task WritableTransactionCapableReplicaSetIsReady()
    {
        var readiness = new MongoDbReadiness(_ => Task.FromResult(new BsonDocument
        {
            { "setName", "rs0" },
            { "isWritablePrimary", true },
            { "maxWireVersion", 21 },
            { "logicalSessionTimeoutMinutes", 30 }
        }));

        Assert.True(await readiness.CheckAsync(default));
    }
}
