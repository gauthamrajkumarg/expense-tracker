using System.Collections.Concurrent;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using ExpenseTracker.Application.Abstractions;
using ExpenseTracker.Application.Identity;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace ExpenseTracker.IntegrationTests;

public sealed class GlobalLogoutTests
{
    private const string Endpoint = "/api/account/sessions/revoke-all";

    [Theory]
    [InlineData("keycloak")]
    [InlineData("redis")]
    public async Task CancelledRequestFaultsKeepOperationalLogsAndExceptionChainsSafe(string dependency)
    {
        using var cancellation = new CancellationTokenSource();
        using var logs = new LogoutTestLogProvider();
        var revokers = new InterruptingRevokers(dependency, () =>
        {
            cancellation.Cancel();
            return new IOException("private-dependency-content@example.test");
        });
        using var factory = new TestApiFactory().WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IIdentitySessionRevoker>();
            services.RemoveAll<IWebSessionRevoker>();
            services.AddSingleton<IIdentitySessionRevoker>(revokers);
            services.AddSingleton<IWebSessionRevoker>(revokers);
            services.AddSingleton<IStartupFilter>(new RequestCancellationStartupFilter(cancellation.Token));
            services.AddLogging(logging => logging.AddProvider(logs));
        }));
        using var client = factory.CreateClient();
        Authenticate(client, "owner-42");

        try
        {
            using var response = await client.PostAsync(Endpoint, null);
            Assert.DoesNotContain("private-dependency-content@example.test", await response.Content.ReadAsStringAsync());
        }
        catch (Exception error) when (error is OperationCanceledException or HttpRequestException or IOException)
        {
            // Once the request is aborted, response writing may itself be cancelled.
            Assert.DoesNotContain("private-dependency-content@example.test", error.ToString());
        }

        Assert.Contains(logs.Messages, message => message.Contains("CorrelationId:", StringComparison.Ordinal)
            && message.Contains($"Category: {dependency}", StringComparison.Ordinal));
        Assert.All(logs.Messages, message => Assert.DoesNotContain("private-dependency-content@example.test", message));
        Assert.Equal(dependency == "keycloak" ? new[] { "keycloak" } : new[] { "keycloak", "redis" }, revokers.Calls);
    }

    [Theory]
    [InlineData("KeycloakAdmin:BaseUrl", "http://identity.example.test")]
    [InlineData("KeycloakAdmin:Realm", "unsafe:realm")]
    [InlineData("KeycloakAdmin:ClientId", "")]
    [InlineData("KeycloakAdmin:ClientSecret", "")]
    [InlineData("ConnectionStrings:redis", "not-valid:private-password")]
    [InlineData("ConnectionStrings:redis", "localhost:6379,password=private-password,defaultDatabase=1")]
    [InlineData("ConnectionStrings:redis", "localhost:6379,password=private-password,defaultDatabase=15")]
    public void InvalidRevocationConfigurationFailsStartupWithoutExposingValues(string key, string value)
    {
        using var factory = new TestApiFactory(configuration: new Dictionary<string, string?>
        {
            ["MongoDb:ConnectionString"] = "mongodb://localhost:27017",
            ["MongoDb:DatabaseName"] = "expense_tracker_test",
            [key] = value
        });
        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        Assert.Contains(key, error.ToString());
        if (value.Length > 0) Assert.DoesNotContain(value, error.ToString());
        Assert.DoesNotContain("private-password", error.ToString());
    }

    [Theory]
    [InlineData("localhost:6379,password=synthetic-config-only")]
    [InlineData("localhost:6379,password=synthetic-config-only,defaultDatabase=0")]
    public async Task SharedRedisDatabaseZeroConfigurationStartsWithoutConnecting(string connectionString)
    {
        using var factory = new TestApiFactory(configuration: new Dictionary<string, string?>
        {
            ["MongoDb:ConnectionString"] = "mongodb://localhost:27017",
            ["MongoDb:DatabaseName"] = "expense_tracker_test",
            ["ConnectionStrings:redis"] = connectionString
        });
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/alive");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task MissingAuthenticationCannotRevokeSessions()
    {
        using var factory = new TestApiFactory();
        using var client = factory.CreateClient();
        using var response = await client.PostAsync(Endpoint, null);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task InjectedSubjectCannotChangeAuthenticatedTargetAndRetriesAreSafe()
    {
        var revokers = new RecordingRevokers();
        using var factory = CreateFactory(revokers);
        using var client = factory.CreateClient();
        Authenticate(client, "owner-42");
        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var response = await client.PostAsJsonAsync(Endpoint, new { subject = "victim-99", issuer = "untrusted" });
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            Assert.Equal("", await response.Content.ReadAsStringAsync());
        }
        Assert.Equal(new[] { "keycloak:owner-42", "redis:owner-42", "keycloak:owner-42", "redis:owner-42" }, revokers.Calls);
        Assert.All(revokers.Identities, identity => Assert.Equal(new UserIdentity(TestApiFactory.Issuer, "owner-42"), identity));
    }

    [Theory]
    [InlineData("keycloak")]
    [InlineData("redis")]
    public async Task DependencyFailuresAreSafeRetryableAndRecoveryCompletes(string dependency)
    {
        var revokers = new RecordingRevokers { FailingDependency = dependency };
        using var logs = new LogoutTestLogProvider();
        using var factory = CreateFactory(revokers, logs);
        using var client = factory.CreateClient();
        Authenticate(client, "owner-42");
        using var failed = await client.PostAsync(Endpoint, null);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failed.StatusCode);
        Assert.NotNull(failed.Headers.RetryAfter);
        var body = await failed.Content.ReadAsStringAsync();
        Assert.DoesNotContain("private-token-secret@example.test", body);
        Assert.Contains(logs.Messages, message => message.Contains("CorrelationId:", StringComparison.Ordinal)
            && message.Contains($"Category: {dependency}", StringComparison.Ordinal));
        Assert.All(logs.Messages, message => Assert.DoesNotContain("private-token-secret@example.test", message));
        Assert.Equal(dependency == "keycloak" ? new[] { "keycloak:owner-42" } : new[] { "keycloak:owner-42", "redis:owner-42" }, revokers.Calls);
        revokers.FailingDependency = null;
        using var recovered = await client.PostAsync(Endpoint, null);
        Assert.Equal(HttpStatusCode.NoContent, recovered.StatusCode);
        Assert.Equal("redis:owner-42", revokers.Calls[^1]);
    }

    [Fact]
    public async Task SixthAttemptIsRateLimitedWithoutBlockingAnotherUser()
    {
        var revokers = new RecordingRevokers { FailingDependency = "keycloak" };
        using var factory = CreateFactory(revokers);
        using var client = factory.CreateClient();
        Authenticate(client, "owner-42");
        for (var attempt = 0; attempt < 5; attempt++)
        {
            using var response = await client.PostAsync(Endpoint, null);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        }
        using var limited = await client.PostAsync(Endpoint, null);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.NotNull(limited.Headers.RetryAfter);
        Assert.Equal(5, revokers.Calls.Count);
        Authenticate(client, "owner-43");
        using var otherUser = await client.PostAsync(Endpoint, null);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, otherUser.StatusCode);
        Assert.Equal("keycloak:owner-43", revokers.Calls[^1]);
    }

    [Fact]
    public async Task OpenApiDocumentsEveryLogoutResponseWithoutAnIdentityBody()
    {
        using var factory = new TestApiFactory().WithWebHostBuilder(builder => builder.UseEnvironment("Development"));
        using var client = factory.CreateClient();
        using var document = JsonDocument.Parse(await client.GetStringAsync("/openapi/v1.json"));
        var operation = document.RootElement.GetProperty("paths").GetProperty(Endpoint).GetProperty("post");
        Assert.Equal("RevokeAllAccountSessions", operation.GetProperty("operationId").GetString());
        Assert.Equal(new[] { "204", "401", "429", "503" }, operation.GetProperty("responses").EnumerateObject().Select(property => property.Name).Order());
        Assert.False(operation.TryGetProperty("requestBody", out _));
    }

    private static Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> CreateFactory(
        RecordingRevokers revokers, LogoutTestLogProvider? logs = null) =>
        new TestApiFactory().WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IIdentitySessionRevoker>();
            services.RemoveAll<IWebSessionRevoker>();
            services.AddSingleton<IIdentitySessionRevoker>(revokers);
            services.AddSingleton<IWebSessionRevoker>(revokers);
            if (logs is not null) services.AddLogging(logging => logging.AddProvider(logs));
        }));

    private static void Authenticate(HttpClient client, string subject)
    {
        var token = new JwtSecurityToken(TestApiFactory.Issuer, TestApiFactory.Audience,
            [new Claim("sub", subject)], DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddMinutes(15),
            new SigningCredentials(TestApiFactory.SigningKey, SecurityAlgorithms.RsaSha256));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
    }

    private sealed class RequestCancellationStartupFilter(CancellationToken cancellationToken) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, nextMiddleware) =>
            {
                context.RequestAborted = cancellationToken;
                await nextMiddleware(context);
            });
            next(app);
        };
    }
}

internal sealed class LogoutTestLogProvider : ILoggerProvider
{
    public ConcurrentQueue<string> Messages { get; } = new();
    public ILogger CreateLogger(string categoryName) => new TestLogger(Messages);
    public void Dispose() { }

    private sealed class TestLogger(ConcurrentQueue<string> messages) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            messages.Enqueue($"{formatter(state, exception)} {exception}");
    }
}

internal sealed class RecordingRevokers : IIdentitySessionRevoker, IWebSessionRevoker
{
    public List<string> Calls { get; } = [];
    public List<UserIdentity> Identities { get; } = [];
    public string? FailingDependency { get; set; }
    Task IIdentitySessionRevoker.RevokeAllAsync(UserIdentity identity, CancellationToken cancellationToken) => Revoke("keycloak", identity);
    Task IWebSessionRevoker.RevokeAllAsync(UserIdentity identity, CancellationToken cancellationToken) => Revoke("redis", identity);
    private Task Revoke(string dependency, UserIdentity identity)
    {
        Calls.Add($"{dependency}:{identity.Subject}");
        Identities.Add(identity);
        return FailingDependency == dependency
            ? Task.FromException(new IOException("private-token-secret@example.test"))
            : Task.CompletedTask;
    }
}
