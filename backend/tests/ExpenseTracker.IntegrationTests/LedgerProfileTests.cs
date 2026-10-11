using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace ExpenseTracker.IntegrationTests;

public sealed class LedgerProfileTests
{
    [Theory]
    [InlineData("GET")]
    [InlineData("PUT")]
    public async Task LedgerProfile_requires_authentication(string method)
    {
        using var factory = new TestApiFactory();
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), "/api/profile");
        if (method == "PUT") request.Content = JsonContent.Create(new { displayName = "Name", homeCurrency = "USD", version = 1 });

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task LedgerProfile_bootstrap_is_idempotent_and_has_no_owner_keys()
    {
        using var factory = new TestApiFactory();
        using var client = AuthenticatedClient(factory, "subject-a", "first@example.test");
        var first = await ReadProfile(client);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token("subject-a", "changed@example.test"));
        var second = await ReadProfile(client);

        Assert.Equal(first.GetProperty("id").GetString(), second.GetProperty("id").GetString());
        Assert.Equal(1, second.GetProperty("version").GetInt64());
        Assert.Equal(JsonValueKind.Null, second.GetProperty("displayName").ValueKind);
        Assert.Equal(JsonValueKind.Null, second.GetProperty("email").ValueKind);
        Assert.Equal(JsonValueKind.Null, second.GetProperty("homeCurrency").ValueKind);
        Assert.False(second.TryGetProperty("ownerKey", out _));
        Assert.False(second.TryGetProperty("issuer", out _));
        Assert.False(second.TryGetProperty("subject", out _));
    }

    [Fact]
    public async Task LedgerProfile_shared_email_does_not_share_profiles()
    {
        using var factory = new TestApiFactory();
        using var firstClient = AuthenticatedClient(factory, "subject-a", "shared@example.test");
        using var secondClient = AuthenticatedClient(factory, "subject-b", "shared@example.test");
        var first = await ReadProfile(firstClient);
        var second = await ReadProfile(secondClient);

        Assert.NotEqual(first.GetProperty("id").GetString(), second.GetProperty("id").GetString());
    }

    [Fact]
    public async Task LedgerProfile_update_normalizes_currency_and_advances_version()
    {
        using var factory = new TestApiFactory();
        using var client = AuthenticatedClient(factory);
        var before = await ReadProfile(client);

        using var response = await client.PutAsJsonAsync("/api/profile", new { displayName = " Gautham ", homeCurrency = "thb", version = 1 });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var profile = document.RootElement;
        Assert.Equal("Gautham", profile.GetProperty("displayName").GetString());
        Assert.Equal("THB", profile.GetProperty("homeCurrency").GetString());
        Assert.Equal(2, profile.GetProperty("version").GetInt64());
        Assert.Equal(before.GetProperty("id").GetString(), profile.GetProperty("id").GetString());
    }

    [Theory]
    [InlineData("Name", "ZZZ", 1, "homeCurrency")]
    [InlineData(" ", "THB", 1, "displayName")]
    [InlineData("Name", "THB", 0, "version")]
    public async Task LedgerProfile_validation_returns_field_problem(string name, string currency, long version, string field)
    {
        using var factory = new TestApiFactory();
        using var client = AuthenticatedClient(factory);
        await ReadProfile(client);

        using var response = await client.PutAsJsonAsync("/api/profile", new { displayName = name, homeCurrency = currency, version });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.True(document.RootElement.GetProperty("errors").TryGetProperty(field, out _));
        Assert.Equal(1, (await ReadProfile(client)).GetProperty("version").GetInt64());
    }

    [Fact]
    public async Task LedgerProfile_stale_version_returns_conflict_without_overwrite()
    {
        using var factory = new TestApiFactory();
        using var client = AuthenticatedClient(factory);
        await ReadProfile(client);
        using var first = await client.PutAsJsonAsync("/api/profile", new { displayName = "First", homeCurrency = "USD", version = 1 });
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        using var response = await client.PutAsJsonAsync("/api/profile", new { displayName = "Stale", homeCurrency = "THB", version = 1 });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("First", (await ReadProfile(client)).GetProperty("displayName").GetString());
    }

    [Theory]
    [InlineData("ownerKey", "other-owner")]
    [InlineData("email", "replacement@example.test")]
    [InlineData("id", "e8cdc311-078d-44eb-a27f-37edc155565b")]
    public async Task LedgerProfile_rejects_client_controlled_metadata(string key, string value)
    {
        using var factory = new TestApiFactory();
        using var client = AuthenticatedClient(factory);
        await ReadProfile(client);

        using var response = await client.PutAsJsonAsync("/api/profile", new Dictionary<string, object>
        {
            ["displayName"] = "Name",
            ["homeCurrency"] = "THB",
            ["version"] = 1,
            [key] = value
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(1, (await ReadProfile(client)).GetProperty("version").GetInt64());
    }

    [Fact]
    public async Task LedgerProfile_other_profile_id_is_indistinguishable_from_missing()
    {
        using var factory = new TestApiFactory();
        using var firstClient = AuthenticatedClient(factory, "subject-a");
        using var otherClient = AuthenticatedClient(factory, "subject-b");
        var first = await ReadProfile(firstClient);

        using var existing = await otherClient.GetAsync($"/api/profile/{first.GetProperty("id").GetString()}");
        using var missing = await otherClient.GetAsync("/api/profile/e8cdc311-078d-44eb-a27f-37edc155565b");

        Assert.Equal(HttpStatusCode.NotFound, existing.StatusCode);
        Assert.Equal(missing.StatusCode, existing.StatusCode);
    }

    [Fact]
    public async Task LedgerProfile_openapi_describes_safe_contract_and_errors()
    {
        using var factory = new TestApiFactory().WithWebHostBuilder(builder => builder.UseEnvironment("Development"));
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var path = document.RootElement.GetProperty("paths").GetProperty("/api/profile");
        Assert.Equal("GetUserProfile", path.GetProperty("get").GetProperty("operationId").GetString());
        Assert.Equal("UpdateUserProfile", path.GetProperty("put").GetProperty("operationId").GetString());
        Assert.True(path.GetProperty("put").GetProperty("responses").TryGetProperty("409", out _));
        var properties = document.RootElement.GetProperty("components").GetProperty("schemas")
            .GetProperty("UserProfileResponse").GetProperty("properties");
        Assert.False(properties.TryGetProperty("ownerKey", out _));
        Assert.True(properties.TryGetProperty("version", out _));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"displayName\":\"Name\",\"homeCurrency\":null,\"version\":1}")]
    [InlineData("{\"displayName\":null,\"homeCurrency\":\"USD\",\"version\":1}")]
    [InlineData("{invalid}")]
    public async Task LedgerProfile_missing_or_malformed_fields_return_problem(string body)
    {
        using var factory = new TestApiFactory();
        using var client = AuthenticatedClient(factory);
        await ReadProfile(client);
        using var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");

        using var response = await client.PutAsync("/api/profile", content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(1, (await ReadProfile(client)).GetProperty("version").GetInt64());
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task LedgerProfile_malformed_json_returns_bad_request_in_every_environment(string environment)
    {
        using var factory = new TestApiFactory().WithWebHostBuilder(builder => builder.UseEnvironment(environment));
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token("subject-a", "metadata@example.test"));
        using var content = new StringContent("{invalid}", System.Text.Encoding.UTF8, "application/json");

        using var response = await client.PutAsync("/api/profile", content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task LedgerProfile_update_is_scoped_to_authenticated_owner()
    {
        using var factory = new TestApiFactory();
        using var firstClient = AuthenticatedClient(factory, "subject-a");
        using var otherClient = AuthenticatedClient(factory, "subject-b");
        var first = await ReadProfile(firstClient);
        await ReadProfile(otherClient);

        using var response = await otherClient.PutAsJsonAsync("/api/profile",
            new { displayName = "Other", homeCurrency = "USD", version = 1 });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var unchanged = await ReadProfile(firstClient);
        Assert.Equal(first.GetProperty("id").GetString(), unchanged.GetProperty("id").GetString());
        Assert.Equal(JsonValueKind.Null, unchanged.GetProperty("displayName").ValueKind);
        Assert.Equal(1, unchanged.GetProperty("version").GetInt64());
    }

    [Fact]
    public async Task LedgerProfile_concurrent_updates_have_one_winner()
    {
        using var factory = new TestApiFactory();
        using var client = AuthenticatedClient(factory);
        await ReadProfile(client);

        var responses = await Task.WhenAll(
            client.PutAsJsonAsync("/api/profile", new { displayName = "First", homeCurrency = "USD", version = 1 }),
            client.PutAsJsonAsync("/api/profile", new { displayName = "Second", homeCurrency = "THB", version = 1 }));
        try
        {
            Assert.Single(responses, response => response.StatusCode == HttpStatusCode.OK);
            Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Conflict);
            Assert.Equal(2, (await ReadProfile(client)).GetProperty("version").GetInt64());
        }
        finally
        {
            foreach (var response in responses) response.Dispose();
        }
    }

    private static HttpClient AuthenticatedClient(TestApiFactory factory, string subject = "subject-a", string email = "same@example.test")
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(subject, email));
        return client;
    }

    private static string Token(string subject, string email) => new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
        issuer: TestApiFactory.Issuer, audience: TestApiFactory.Audience,
        claims: [new Claim("sub", subject), new Claim("email", email)],
        notBefore: DateTime.UtcNow.AddMinutes(-1), expires: DateTime.UtcNow.AddMinutes(15),
        signingCredentials: new SigningCredentials(TestApiFactory.SigningKey, SecurityAlgorithms.RsaSha256)));

    private static async Task<JsonElement> ReadProfile(HttpClient client)
    {
        using var response = await client.GetAsync("/api/profile");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }
}
