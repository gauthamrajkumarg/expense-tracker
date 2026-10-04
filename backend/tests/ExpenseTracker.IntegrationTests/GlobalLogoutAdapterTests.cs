using System.Net;
using System.Reflection;
using ExpenseTracker.Application.Identity;
using ExpenseTracker.Infrastructure.Identity;
using Microsoft.Extensions.Options;
using OpenTelemetry;
using StackExchange.Redis;
using Xunit;

namespace ExpenseTracker.IntegrationTests;

public sealed class GlobalLogoutAdapterTests
{
    private static readonly UserIdentity Identity = new(TestApiFactory.Issuer, "owner-42");
    private static IOptions<KeycloakAdminOptions> Settings => Options.Create(new KeycloakAdminOptions
    {
        BaseUrl = "https://internal-identity.example.test",
        Realm = "expense-tracker",
        ClientId = "backend-session-admin",
        ClientSecret = "test-only-client-secret",
        Issuer = TestApiFactory.Issuer
    });

    [Theory]
    [InlineData("token")]
    [InlineData("logout")]
    public async Task KeycloakSanitizesNonCancellationFaultsAfterRequestCancellation(string phase)
    {
        using var cancellation = new CancellationTokenSource();
        using var handler = new StubHandler(request =>
        {
            if (request.RequestUri!.AbsolutePath.EndsWith($"/{phase}", StringComparison.Ordinal))
            {
                cancellation.Cancel();
                return Task.FromException<HttpResponseMessage>(new IOException("private-dependency-content@example.test"));
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new StringContent("{\"access_token\":\"backend-only-access-token\"}") });
        });
        using var client = new HttpClient(handler);
        var revoker = new KeycloakSessionRevoker(client, Settings);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => revoker.RevokeAllAsync(Identity, cancellation.Token));

        Assert.Null(error.InnerException);
        Assert.DoesNotContain("private-dependency-content@example.test", error.ToString());
    }

    [Theory]
    [InlineData("token")]
    [InlineData("logout")]
    public async Task KeycloakPropagatesGenuineCancellationWithASafeExceptionChain(string phase)
    {
        using var cancellation = new CancellationTokenSource();
        using var handler = new StubHandler(request =>
        {
            if (request.RequestUri!.AbsolutePath.EndsWith($"/{phase}", StringComparison.Ordinal))
            {
                cancellation.Cancel();
                return Task.FromException<HttpResponseMessage>(new OperationCanceledException(
                    "private-dependency-content@example.test", new IOException("private-inner-content"), cancellation.Token));
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new StringContent("{\"access_token\":\"backend-only-access-token\"}") });
        });
        using var client = new HttpClient(handler);
        var revoker = new KeycloakSessionRevoker(client, Settings);

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => revoker.RevokeAllAsync(Identity, cancellation.Token));

        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.Null(error.InnerException);
        Assert.DoesNotContain("private-dependency-content@example.test", error.ToString());
        Assert.DoesNotContain("private-inner-content", error.ToString());
    }

    [Theory]
    [InlineData(HttpStatusCode.NoContent)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task KeycloakUsesOnlyBackendClientCredentialsAndRetriesMissingSessions(HttpStatusCode logoutStatus)
    {
        var requests = new List<(string Path, string? Authorization, string Body)>();
        using var handler = new StubHandler(async request =>
        {
            Assert.True(Sdk.SuppressInstrumentation);
            requests.Add((request.RequestUri!.AbsolutePath, request.Headers.Authorization?.ToString(),
                request.Content is null ? "" : await request.Content.ReadAsStringAsync()));
            return request.RequestUri.AbsolutePath.EndsWith("/token", StringComparison.Ordinal)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"access_token\":\"backend-only-access-token\"}") }
                : new HttpResponseMessage(logoutStatus);
        });
        using var client = new HttpClient(handler);
        var revoker = new KeycloakSessionRevoker(client, Settings);
        await revoker.RevokeAllAsync(Identity, CancellationToken.None);
        await revoker.RevokeAllAsync(Identity, CancellationToken.None);
        Assert.Equal(4, requests.Count);
        foreach (var offset in new[] { 0, 2 })
        {
            Assert.Equal("/realms/expense-tracker/protocol/openid-connect/token", requests[offset].Path);
            Assert.Null(requests[offset].Authorization);
            Assert.Equal("grant_type=client_credentials&client_id=backend-session-admin&client_secret=test-only-client-secret", requests[offset].Body);
            Assert.Equal("/admin/realms/expense-tracker/users/owner-42/logout", requests[offset + 1].Path);
            Assert.Equal("Bearer backend-only-access-token", requests[offset + 1].Authorization);
            Assert.Equal("", requests[offset + 1].Body);
        }
    }

    [Theory]
    [InlineData("token-failure")]
    [InlineData("missing-token")]
    [InlineData("malformed-token")]
    [InlineData("logout-failure")]
    public async Task KeycloakDependencyErrorsAreSanitized(string scenario)
    {
        using var handler = new StubHandler(request => Task.FromResult(
            request.RequestUri!.AbsolutePath.EndsWith("/token", StringComparison.Ordinal)
                ? new HttpResponseMessage(scenario == "token-failure" ? HttpStatusCode.Unauthorized : HttpStatusCode.OK)
                {
                    Content = new StringContent(scenario switch
                    {
                        "missing-token" => "{}",
                        "malformed-token" => "private-token-secret@example.test",
                        _ => "{\"access_token\":\"backend-only-access-token\"}"
                    })
                }
                : new HttpResponseMessage(HttpStatusCode.Forbidden) { Content = new StringContent("private-token-secret@example.test") }));
        using var client = new HttpClient(handler);
        var revoker = new KeycloakSessionRevoker(client, Settings);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => revoker.RevokeAllAsync(Identity, CancellationToken.None));
        Assert.DoesNotContain("private-token-secret@example.test", error.ToString());
        Assert.DoesNotContain("backend-only-access-token", error.ToString());
    }

    [Fact]
    public async Task AdaptersRejectUntrustedIssuerBeforeContactingDependencies()
    {
        using var handler = new StubHandler(_ => throw new InvalidOperationException("Dependency must not be called."));
        using var client = new HttpClient(handler);
        var untrusted = Identity with { Issuer = "https://untrusted.example.test" };
        var keycloak = new KeycloakSessionRevoker(client, Settings);
        using var redis = new RedisWebSessionRevoker(() => throw new InvalidOperationException("Dependency must not be called."), Settings);
        await Assert.ThrowsAsync<InvalidOperationException>(() => keycloak.RevokeAllAsync(untrusted, CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => redis.RevokeAllAsync(untrusted, CancellationToken.None));
    }

    [Theory]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("owner/../victim")]
    [InlineData("owner\\victim")]
    public async Task KeycloakRejectsSubjectsThatCanChangeTheAdminPath(string subject)
    {
        var contacted = false;
        using var handler = new StubHandler(_ =>
        {
            contacted = true;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new StringContent("{\"access_token\":\"backend-only-access-token\"}") });
        });
        using var client = new HttpClient(handler);
        var revoker = new KeycloakSessionRevoker(client, Settings);
        await Assert.ThrowsAsync<InvalidOperationException>(() => revoker.RevokeAllAsync(Identity with { Subject = subject }, CancellationToken.None));
        Assert.False(contacted);
    }

    [Fact]
    public async Task RedisUsesSharedRealmUserIndexAndSessionPrefixOnEveryRetry()
    {
        var arguments = new List<(RedisKey[] Keys, RedisValue[] Values)>();
        var database = DispatchProxy.Create<IDatabase, RedisTestProxy>();
        ((RedisTestProxy)(object)database).InvokeMethod = (method, values) =>
        {
            Assert.Equal("ScriptEvaluateAsync", method.Name);
            arguments.Add(((RedisKey[])values![1]!, (RedisValue[])values[2]!));
            return Task.FromResult(RedisResult.Create((RedisValue)0));
        };
        var connection = DispatchProxy.Create<IConnectionMultiplexer, RedisTestProxy>();
        ((RedisTestProxy)(object)connection).InvokeMethod = (method, values) => method.Name switch
        {
            "GetDatabase" => (int)values![0]! == 0 ? database : throw new InvalidOperationException("Revocation must select the shared database zero."),
            "Dispose" => null,
            _ => throw new InvalidOperationException(method.Name)
        };
        using var revoker = new RedisWebSessionRevoker(() => connection, Settings);
        await revoker.RevokeAllAsync(Identity, CancellationToken.None);
        await revoker.RevokeAllAsync(Identity, CancellationToken.None);
        Assert.Equal(2, arguments.Count);
        Assert.All(arguments, invocation =>
        {
            Assert.Equal("auth:expense-tracker:user:owner-42:sessions", Assert.Single(invocation.Keys).ToString());
            Assert.Equal("auth:expense-tracker:session:", Assert.Single(invocation.Values).ToString());
        });
    }

    [Fact]
    public async Task RedisCanRetryAnInitialConnectionFailure()
    {
        var attempts = 0;
        var database = DispatchProxy.Create<IDatabase, RedisTestProxy>();
        ((RedisTestProxy)(object)database).InvokeMethod = (_, _) => Task.FromResult(RedisResult.Create((RedisValue)0));
        var connection = DispatchProxy.Create<IConnectionMultiplexer, RedisTestProxy>();
        ((RedisTestProxy)(object)connection).InvokeMethod = (method, _) => method.Name == "GetDatabase" ? database : null;
        using var revoker = new RedisWebSessionRevoker(() =>
        {
            attempts++;
            if (attempts == 1) throw new IOException("Redis is temporarily unavailable.");
            return connection;
        }, Settings);
        await Assert.ThrowsAsync<IOException>(() => revoker.RevokeAllAsync(Identity, CancellationToken.None));
        await revoker.RevokeAllAsync(Identity, CancellationToken.None);
        Assert.Equal(2, attempts);
    }

    private sealed class StubHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => send(request);
    }
}

public class RedisTestProxy : DispatchProxy
{
    public Func<MethodInfo, object?[]?, object?> InvokeMethod { get; set; } = null!;
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => InvokeMethod(targetMethod!, args);
}
