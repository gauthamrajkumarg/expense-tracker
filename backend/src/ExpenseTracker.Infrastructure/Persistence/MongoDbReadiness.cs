using ExpenseTracker.Application.Abstractions;
using MongoDB.Bson;
using MongoDB.Driver;

namespace ExpenseTracker.Infrastructure.Persistence;

public sealed class MongoDbReadiness : IDataStoreReadiness
{
    private const long MinimumTransactionWireVersion = 7;
    private readonly Func<CancellationToken, Task<BsonDocument>> hello;

    public MongoDbReadiness(IMongoDatabase database)
        : this(cancellationToken => database.RunCommandAsync<BsonDocument>(
            new BsonDocument("hello", 1),
            cancellationToken: cancellationToken))
    {
    }

    internal MongoDbReadiness(Func<CancellationToken, Task<BsonDocument>> hello)
    {
        this.hello = hello;
    }

    public async Task<bool> CheckAsync(CancellationToken cancellationToken)
    {
        try
        {
            var response = await hello(cancellationToken);
            return IsWritableTransactionCapableReplicaSet(response);
        }
        catch (MongoException)
        {
            return false;
        }
        catch (TimeoutException)
        {
            return false;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    private static bool IsWritableTransactionCapableReplicaSet(BsonDocument response) =>
        response.TryGetValue("setName", out var setName)
        && setName.IsString
        && !string.IsNullOrWhiteSpace(setName.AsString)
        && response.TryGetValue("isWritablePrimary", out var isWritablePrimary)
        && isWritablePrimary.IsBoolean
        && isWritablePrimary.AsBoolean
        && response.TryGetValue("maxWireVersion", out var maxWireVersion)
        && maxWireVersion.IsNumeric
        && maxWireVersion.ToInt64() >= MinimumTransactionWireVersion
        && response.TryGetValue("logicalSessionTimeoutMinutes", out var logicalSessionTimeout)
        && logicalSessionTimeout.IsNumeric;
}

