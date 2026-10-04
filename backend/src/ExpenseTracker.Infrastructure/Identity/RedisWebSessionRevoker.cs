using ExpenseTracker.Application.Abstractions;
using ExpenseTracker.Application.Identity;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace ExpenseTracker.Infrastructure.Identity;

public sealed class RedisWebSessionRevoker(Func<IConnectionMultiplexer> connect, IOptions<KeycloakAdminOptions> options) : IWebSessionRevoker, IDisposable
{
    private readonly object connectionLock = new();
    private IConnectionMultiplexer? connection;

    public async Task RevokeAllAsync(UserIdentity identity, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        if (!string.Equals(identity.Issuer, settings.Issuer, StringComparison.Ordinal) || string.IsNullOrWhiteSpace(identity.Subject))
        {
            throw new InvalidOperationException("Identity is outside the configured realm.");
        }
        cancellationToken.ThrowIfCancellationRequested();
        // One atomic operation retains the index until every indexed session has been deleted.
        const string script = """
            local sessions = redis.call('SMEMBERS', KEYS[1])
            for _, session in ipairs(sessions) do
                redis.call('DEL', ARGV[1] .. session)
            end
            redis.call('DEL', KEYS[1])
            return #sessions
            """;
        IConnectionMultiplexer currentConnection;
        lock (connectionLock)
        {
            // Cache only successful initialization; a failed connection can be retried.
            currentConnection = connection ??= connect();
        }
        await currentConnection.GetDatabase(0).ScriptEvaluateAsync(script,
            [$"auth:{settings.Realm}:user:{identity.Subject}:sessions"],
            [$"auth:{settings.Realm}:session:"]).WaitAsync(cancellationToken);
    }

    public void Dispose()
    {
        lock (connectionLock)
        {
            connection?.Dispose();
        }
    }
}
