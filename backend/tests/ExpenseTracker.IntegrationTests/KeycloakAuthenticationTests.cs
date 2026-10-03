using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using ExpenseTracker.Application.Identity;
using StackExchange.Redis;
using Xunit;

namespace ExpenseTracker.IntegrationTests;

public sealed class KeycloakAuthenticationTests
{
    [LiveAuthFact]
    public async Task ImportedProviderValidatesTokensPersistsIdentitiesAndRevokesSessions()
    {
        await using var fixture = await KeycloakFixture.StartAsync();
        var login = await fixture.CommandAsync("login");
        var token = login.GetProperty("tokens").GetProperty("access_token").GetString()!;
        var refresh = login.GetProperty("tokens").GetProperty("refresh_token").GetString()!;
        var subject = login.GetProperty("user").GetProperty("subject").GetString()!;
        using var factory = fixture.CreateApi();
        using var client = factory.CreateClient();
        using var missing = await client.GetAsync(TestApiFactory.ProtectedEndpoint);
        Assert.Equal(HttpStatusCode.Unauthorized, missing.StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var valid = await client.GetAsync(TestApiFactory.ProtectedEndpoint);
        Assert.Equal(HttpStatusCode.OK, valid.StatusCode);
        var identity = await valid.Content.ReadFromJsonAsync<UserIdentity>();
        Assert.True(identity?.Issuer == fixture.Issuer && identity.Subject == subject, "Stable provider identity mismatch");
        foreach (var setting in new[] { "Authentication:Issuer", "Authentication:Audience" })
        {
            using var negativeFactory = fixture.CreateApi(setting, setting.EndsWith("Issuer", StringComparison.Ordinal) ? "http://localhost:1/realms/expense-tracker" : "other-api");
            using var negative = negativeFactory.CreateClient();
            negative.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var denied = await negative.GetAsync(TestApiFactory.ProtectedEndpoint);
            Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        }
        var parts = token.Split('.');
        parts[2] = (parts[2][0] == 'a' ? "b" : "a") + parts[2][1..];
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", string.Join('.', parts));
        using var forged = await client.GetAsync(TestApiFactory.ProtectedEndpoint);
        Assert.Equal(HttpStatusCode.Unauthorized, forged.StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        await fixture.CommandAsync("restart");
        var persisted = await fixture.CommandAsync("persisted");
        Assert.True(persisted.GetProperty("persisted").GetBoolean());
        using var ready = await client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        await fixture.CommandAsync("stop-provider");
        try
        {
            using var unavailable = await client.GetAsync("/health");
            using var live = await client.GetAsync("/alive");
            Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
            Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        }
        finally { await fixture.CommandAsync("start-provider"); }
        using var recovered = await client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, recovered.StatusCode);

        using var redis = await ConnectionMultiplexer.ConnectAsync(fixture.RedisConnection);
        var database = redis.GetDatabase();
        var sessionA = Guid.NewGuid().ToString("N");
        var sessionB = Guid.NewGuid().ToString("N");
        var userKey = $"auth:expense-tracker:user:{subject}:sessions";
        var firstKey = "auth:expense-tracker:session:" + sessionA;
        var secondKey = "auth:expense-tracker:session:" + sessionB;
        await database.StringSetAsync(firstKey, "disposable-encrypted-record", TimeSpan.FromMinutes(5));
        await database.StringSetAsync(secondKey, "disposable-encrypted-record", TimeSpan.FromMinutes(5));
        await database.SetAddAsync(userKey, new RedisValue[] { sessionA, sessionB });
        using var revoked = await client.PostAsync("/api/account/sessions/revoke-all", null);
        Assert.Equal(HttpStatusCode.NoContent, revoked.StatusCode);
        Assert.False(await database.KeyExistsAsync(userKey));
        Assert.False(await database.KeyExistsAsync(firstKey));
        Assert.False(await database.KeyExistsAsync(secondKey));
        var invalidated = await fixture.CommandAsync("refresh", refresh);
        Assert.False(invalidated.GetProperty("valid").GetBoolean());
        using var repeated = await client.PostAsync("/api/account/sessions/revoke-all", null);
        Assert.Equal(HttpStatusCode.NoContent, repeated.StatusCode);

        var currentDevice = await fixture.CommandAsync("login");
        var currentRefresh = currentDevice.GetProperty("tokens").GetProperty("refresh_token").GetString();
        await fixture.CommandAsync("logout", currentRefresh);
        var currentInvalidated = await fixture.CommandAsync("refresh", currentRefresh);
        Assert.False(currentInvalidated.GetProperty("valid").GetBoolean());

        var disabled = await fixture.CommandAsync("login");
        await fixture.CommandAsync("disable");
        var disabledRefresh = await fixture.CommandAsync("refresh", disabled.GetProperty("tokens").GetProperty("refresh_token").GetString());
        Assert.False(disabledRefresh.GetProperty("valid").GetBoolean());
        var expired = await fixture.CommandAsync("expired");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", expired.GetProperty("access_token").GetString());
        using var expiredResponse = await client.GetAsync(TestApiFactory.ProtectedEndpoint);
        Assert.Equal(HttpStatusCode.Unauthorized, expiredResponse.StatusCode);
    }
}
