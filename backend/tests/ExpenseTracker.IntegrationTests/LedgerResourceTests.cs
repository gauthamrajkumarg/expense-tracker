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

public sealed class LedgerResourceTests
{
    [Theory]
    [InlineData("accounts", "GET")]
    [InlineData("accounts", "POST")]
    [InlineData("accounts", "PATCH")]
    [InlineData("accounts", "DELETE")]
    [InlineData("categories", "GET")]
    [InlineData("categories", "POST")]
    [InlineData("categories", "PATCH")]
    [InlineData("categories", "DELETE")]
    public async Task Resources_require_authentication(string resource, string method)
    {
        using var factory = new TestApiFactory();
        using var client = factory.CreateClient();
        var path = $"/api/{resource}" + (method is "PATCH" or "DELETE" ? "/00000000-0000-0000-0000-000000000123?version=1" : "");
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (method is "POST" or "PATCH") request.Content = JsonContent.Create(new { });
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Theory]
    [InlineData("accounts")]
    [InlineData("categories")]
    public async Task Personal_resource_lifecycle_preserves_archive_and_conflicts_on_stale_writes(string resource)
    {
        using var factory = new TestApiFactory();
        using var client = Client(factory);
        var created = await Create(client, resource, " Wallet ");
        var id = created.GetProperty("id").GetString();
        Assert.Equal("Wallet", created.GetProperty("name").GetString());
        Assert.Equal("active", created.GetProperty("status").GetString());
        Assert.False(created.TryGetProperty("ownerKey", out _));
        Assert.False(created.TryGetProperty("issuer", out _));
        Assert.False(created.TryGetProperty("subject", out _));
        if (resource == "accounts") Assert.Equal("-12.3400000000000000001", created.GetProperty("openingBalance").GetString());
        using var updated = await client.PatchAsJsonAsync($"/api/{resource}/{id}", UpdateBody(resource, "Savings", 1));
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        using var stale = await client.PatchAsJsonAsync($"/api/{resource}/{id}", UpdateBody(resource, "Stale", 1));
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        var current = await Read(client, $"/api/{resource}/{id}");
        Assert.Equal("Savings", current.GetProperty("name").GetString());
        Assert.Equal(2, current.GetProperty("version").GetInt64());
        using var staleDelete = await client.DeleteAsync($"/api/{resource}/{id}?version=1");
        Assert.Equal(HttpStatusCode.Conflict, staleDelete.StatusCode);
        using var archive = await client.DeleteAsync($"/api/{resource}/{id}?version=2");
        Assert.Equal(HttpStatusCode.OK, archive.StatusCode);
        Assert.Equal("archived", (await Read(client, $"/api/{resource}/{id}")).GetProperty("status").GetString());
        var listed = await Read(client, $"/api/{resource}");
        Assert.DoesNotContain(listed.EnumerateArray(), item => item.GetProperty("id").GetString() == id);
        var all = await Read(client, $"/api/{resource}?includeArchived=true");
        Assert.Contains(all.EnumerateArray(), item => item.GetProperty("id").GetString() == id);
    }

    [Theory]
    [InlineData("accounts", "GET")]
    [InlineData("accounts", "PATCH")]
    [InlineData("accounts", "DELETE")]
    [InlineData("categories", "GET")]
    [InlineData("categories", "PATCH")]
    [InlineData("categories", "DELETE")]
    public async Task Cross_user_identifiers_are_indistinguishable_from_missing(string resource, string method)
    {
        using var factory = new TestApiFactory();
        using var owner = Client(factory);
        using var other = Client(factory, "other");
        var created = await Create(owner, resource, "Private");
        var id = created.GetProperty("id").GetString();
        foreach (var candidate in new[] { id, "00000000-0000-0000-0000-000000000123" })
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), $"/api/{resource}/{candidate}?version=1");
            if (method == "PATCH") request.Content = JsonContent.Create(UpdateBody(resource, "Changed", 1));
            using var response = await other.SendAsync(request);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal("Resource not found.", json.RootElement.GetProperty("title").GetString());
        }
        var list = await Read(other, $"/api/{resource}");
        Assert.DoesNotContain(list.EnumerateArray(), item => item.GetProperty("id").GetString() == id);
        Assert.Equal("Private", (await Read(owner, $"/api/{resource}/{id}")).GetProperty("name").GetString());
    }

    [Theory]
    [InlineData("accounts")]
    [InlineData("categories")]
    public async Task Normalized_names_conflict_only_within_owner_and_relevant_type(string resource)
    {
        using var factory = new TestApiFactory();
        using var client = Client(factory);
        using var other = Client(factory, "other");
        await Create(client, resource, "Wallet");
        using var duplicate = await client.PostAsJsonAsync($"/api/{resource}", CreateBody(resource, " wallet "));
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        await Create(other, resource, "wallet");
        if (resource == "categories")
        {
            using var otherType = await client.PostAsJsonAsync("/api/categories", new { name = "wallet", transactionType = "income" });
            Assert.Equal(HttpStatusCode.Created, otherType.StatusCode);
        }
    }

    [Theory]
    [InlineData("accounts")]
    [InlineData("categories")]
    public async Task Invalid_names_and_unknown_fields_have_no_persistence_side_effect(string resource)
    {
        using var factory = new TestApiFactory();
        using var client = Client(factory);
        foreach (var name in new[] { "", "   ", new string('a', 101) })
        {
            using var response = await client.PostAsJsonAsync($"/api/{resource}", CreateBody(resource, name));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        }
        var body = resource == "accounts"
            ? "{\"name\":\"Injected\",\"type\":\"cash\",\"currency\":\"USD\",\"openingBalance\":\"0\",\"ownerKey\":\"other\"}"
            : "{\"name\":\"Injected\",\"transactionType\":\"expense\",\"isSystemDefault\":true}";
        using var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
        using var unknown = await client.PostAsync($"/api/{resource}", content);
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        Assert.DoesNotContain((await Read(client, $"/api/{resource}")).EnumerateArray(), item => item.GetProperty("name").GetString() == "Injected");
    }

    [Theory]
    [InlineData("ZZZ", "0", "cash")]
    [InlineData("USD", "NaN", "cash")]
    [InlineData("USD", "0", "credit")]
    public async Task Account_currency_amount_and_type_are_validated(string currency, string openingBalance, string type)
    {
        using var factory = new TestApiFactory();
        using var client = Client(factory);
        using var response = await client.PostAsJsonAsync("/api/accounts", new { name = "Wallet", type, currency, openingBalance });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty((await Read(client, "/api/accounts")).EnumerateArray());
    }

    [Fact]
    public async Task Opening_balance_cannot_be_rewritten_and_update_duplicates_conflict()
    {
        using var factory = new TestApiFactory();
        using var client = Client(factory);
        var first = await Create(client, "accounts", "First");
        await Create(client, "accounts", "Second");
        var id = first.GetProperty("id").GetString();
        using var invalid = await client.PatchAsJsonAsync($"/api/accounts/{id}", new { name = "Changed", openingBalance = "999", version = 1 });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var duplicate = await client.PatchAsJsonAsync($"/api/accounts/{id}", new { name = " second ", version = 1 });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal(1, (await Read(client, $"/api/accounts/{id}")).GetProperty("version").GetInt64());
    }

    [Fact]
    public async Task System_defaults_are_shared_idempotent_and_immutable()
    {
        using var factory = new TestApiFactory();
        using var client = Client(factory);
        using var other = Client(factory, "other");
        var first = await Read(client, "/api/categories");
        var second = await Read(other, "/api/categories");
        Assert.Equal(4, first.GetArrayLength());
        Assert.Equal(first.GetRawText(), second.GetRawText());
        foreach (var category in first.EnumerateArray())
        {
            Assert.True(category.GetProperty("isSystemDefault").GetBoolean());
            Assert.False(string.IsNullOrEmpty(category.GetProperty("icon").GetString()));
            Assert.False(string.IsNullOrEmpty(category.GetProperty("colorToken").GetString()));
            var id = category.GetProperty("id").GetString();
            using var update = await client.PatchAsJsonAsync($"/api/categories/{id}", UpdateBody("categories", "Changed", 1));
            using var archive = await client.DeleteAsync($"/api/categories/{id}?version=1");
            Assert.Equal(HttpStatusCode.Conflict, update.StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, archive.StatusCode);
        }
        var income = await Read(client, "/api/categories?type=income");
        Assert.Equal(2, income.GetArrayLength());
        Assert.All(income.EnumerateArray(), c => Assert.Equal("income", c.GetProperty("transactionType").GetString()));
        using var invalid = await client.GetAsync("/api/categories?type=transfer");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
    }

    [Theory]
    [InlineData("accounts")]
    [InlineData("categories")]
    public async Task Concurrent_updates_have_one_winner(string resource)
    {
        using var factory = new TestApiFactory();
        using var client = Client(factory);
        var created = await Create(client, resource, "Initial");
        var id = created.GetProperty("id").GetString();
        var responses = await Task.WhenAll(
            client.PatchAsJsonAsync($"/api/{resource}/{id}", UpdateBody(resource, "First", 1)),
            client.PatchAsJsonAsync($"/api/{resource}/{id}", UpdateBody(resource, "Second", 1)));
        try
        {
            Assert.Single(responses, response => response.StatusCode == HttpStatusCode.OK);
            Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Conflict);
        }
        finally { foreach (var response in responses) response.Dispose(); }
    }

    [Fact]
    public async Task Openapi_describes_profile_and_safe_resource_contracts()
    {
        using var factory = new TestApiFactory().WithWebHostBuilder(b => b.UseEnvironment("Development"));
        using var client = factory.CreateClient();
        var document = await Read(client, "/openapi/v1.json");
        var paths = document.GetProperty("paths");
        Assert.True(paths.TryGetProperty("/api/profile", out _));
        foreach (var resource in new[] { "accounts", "categories" })
        {
            Assert.True(paths.GetProperty($"/api/{resource}").TryGetProperty("post", out _));
            var id = resource == "accounts" ? "accountId" : "categoryId";
            var patch = paths.GetProperty($"/api/{resource}/{{{id}}}").GetProperty("patch");
            Assert.True(patch.GetProperty("responses").TryGetProperty("409", out _));
            Assert.True(patch.GetProperty("responses").TryGetProperty("404", out _));
        }
        var schemas = document.GetProperty("components").GetProperty("schemas");
        Assert.Equal("string", schemas.GetProperty("FinancialAccountResponse").GetProperty("properties").GetProperty("openingBalance").GetProperty("type").GetString());
        Assert.False(schemas.GetProperty("CategoryResponse").GetProperty("properties").TryGetProperty("ownerKey", out _));
    }

    private static object CreateBody(string resource, string name) => resource == "accounts"
        ? new { name, type = "cash", currency = "usd", openingBalance = "-12.3400000000000000001" }
        : (object)new { name, transactionType = "expense", icon = " custom@icon ", colorToken = "blue" };

    private static object UpdateBody(string resource, string name, long version) => resource == "accounts"
        ? new { name, version }
        : (object)new { name, transactionType = "expense", version };

    private static async Task<JsonElement> Create(HttpClient client, string resource, string name)
    {
        using var response = await client.PostAsJsonAsync($"/api/{resource}", CreateBody(resource, name));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await Json(response);
    }

    private static async Task<JsonElement> Read(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await Json(response);
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    private static HttpClient Client(TestApiFactory factory, string subject = "owner")
    {
        var client = factory.CreateClient();
        var token = new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            issuer: TestApiFactory.Issuer, audience: TestApiFactory.Audience, claims: [new Claim("sub", subject)],
            notBefore: DateTime.UtcNow.AddMinutes(-1), expires: DateTime.UtcNow.AddMinutes(15),
            signingCredentials: new SigningCredentials(TestApiFactory.SigningKey, SecurityAlgorithms.RsaSha256)));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }
}
