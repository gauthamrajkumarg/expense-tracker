using ExpenseTracker.Application.Abstractions;
using MongoDB.Bson;
using MongoDB.Driver;

namespace ExpenseTracker.Infrastructure.Persistence;

public sealed class MongoDbReadiness(IMongoDatabase database) : IDataStoreReadiness
{
    public async Task<bool> CheckAsync(CancellationToken cancellationToken)
    {
        try
        {
            await database.RunCommandAsync<BsonDocument>(
                new BsonDocument("ping", 1),
                cancellationToken: cancellationToken);
            return true;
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
}

