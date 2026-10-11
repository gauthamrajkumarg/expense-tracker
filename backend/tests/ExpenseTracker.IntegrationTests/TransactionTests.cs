using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace ExpenseTracker.IntegrationTests;

public sealed class TransactionTests
{
    [Fact]
    public async Task Lifecycle_preserves_decimal_calendar_date_and_hides_deleted_history()
    {
        using var factory = new TestApiFactory(); using var client = Client(factory);
        var (account, category) = await References(client);
        var created = await Create(client, account, category);
        Assert.Equal("12.3400000000000000001", created.GetProperty("amount").GetString());
        Assert.Equal("THB", created.GetProperty("currency").GetString());
        Assert.Equal("2026-10-06", created.GetProperty("occurredOn").GetString());
        Assert.False(created.TryGetProperty("ownerKey", out _));
        var id = created.GetProperty("id").GetString();
        using var get = await client.GetAsync($"/api/transactions/{id}"); Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        using var update = await client.PatchAsJsonAsync($"/api/transactions/{id}", Body(account, category, amount: "2.5", date: "2026-10-07", version: 1));
        Assert.Equal(HttpStatusCode.OK, update.StatusCode); Assert.Equal(2, (await Json(update)).GetProperty("version").GetInt64());
        using var stale = await client.PatchAsJsonAsync($"/api/transactions/{id}", Body(account, category, version: 1)); Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        using var staleDelete = await client.DeleteAsync($"/api/transactions/{id}?version=1"); Assert.Equal(HttpStatusCode.Conflict, staleDelete.StatusCode);
        using var delete = await client.DeleteAsync($"/api/transactions/{id}?version=2"); Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        using var deleted = await client.GetAsync($"/api/transactions/{id}"); Assert.Equal(HttpStatusCode.NotFound, deleted.StatusCode);
        using var list = await client.GetAsync("/api/transactions"); Assert.Empty((await Json(list)).GetProperty("items").EnumerateArray());
        using var typeChange = await client.PatchAsJsonAsync($"/api/categories/{category}", new { name = "Food", transactionType = "income", version = 1 });
        Assert.Equal(HttpStatusCode.Conflict, typeChange.StatusCode);
    }

    [Theory]
    [InlineData("0", "2026-10-06", "expense", null)]
    [InlineData("-1", "2026-10-06", "expense", null)]
    [InlineData("1.00000000000000000000000000001", "2026-10-06", "expense", null)]
    [InlineData("1", "2026-10-06", "income", null)]
    [InlineData("1", "2026-10-06", "other", null)]
    [InlineData("1", "2026-02-30", "expense", null)]
    [InlineData("1", "2026-10-06T00:00:00Z", "expense", null)]
    [InlineData("1", "0001-01-01", "expense", null)]
    [InlineData("1", "2026-10-06", "expense", "USD")]
    [InlineData("1", "2026-10-06", "expense", "NOT")]
    public async Task Invalid_transaction_inputs_are_safe_validation(string amount, string date, string type, string? currency)
    {
        using var factory = new TestApiFactory(); using var client = Client(factory);
        var (account, category) = await References(client);
        using var result = await client.PostAsJsonAsync("/api/transactions", Body(account, category, amount, date, type, currency));
        Assert.Equal(HttpStatusCode.BadRequest, result.StatusCode);
        Assert.Equal("application/problem+json", result.Content.Headers.ContentType?.MediaType);
        if (currency is not null) Assert.True((await Json(result)).GetProperty("errors").TryGetProperty("currency", out _));
        using var list = await client.GetAsync("/api/transactions"); Assert.Empty((await Json(list)).GetProperty("items").EnumerateArray());
    }

    [Theory]
    [InlineData("account")]
    [InlineData("category")]
    public async Task Inaccessible_references_are_missing_and_archived_references_are_validation(string resource)
    {
        using var factory = new TestApiFactory(); using var client = Client(factory); using var other = Client(factory, "other");
        var (account, category) = await References(client); var (otherAccount, otherCategory) = await References(other);
        using var inaccessible = await client.PostAsJsonAsync("/api/transactions", Body(resource == "account" ? otherAccount : account, resource == "category" ? otherCategory : category));
        Assert.Equal(HttpStatusCode.NotFound, inaccessible.StatusCode);
        using var archive = await client.DeleteAsync($"/api/{(resource == "account" ? "accounts" : "categories")}/{(resource == "account" ? account : category)}?version=1");
        Assert.Equal(HttpStatusCode.OK, archive.StatusCode);
        using var invalid = await client.PostAsJsonAsync("/api/transactions", Body(account, category)); Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("PATCH")]
    [InlineData("DELETE")]
    public async Task Cross_owner_transaction_ids_are_indistinguishable_from_missing(string method)
    {
        using var factory = new TestApiFactory(); using var client = Client(factory); using var other = Client(factory, "other");
        var (account, category) = await References(client); var created = await Create(client, account, category);
        using var request = new HttpRequestMessage(new HttpMethod(method), $"/api/transactions/{created.GetProperty("id").GetString()}?version=1");
        if (method == "PATCH") request.Content = JsonContent.Create(Body(account, category, version: 1));
        using var result = await other.SendAsync(request); Assert.Equal(HttpStatusCode.NotFound, result.StatusCode);
        using var list = await other.GetAsync($"/api/transactions?accountId={account}"); Assert.Empty((await Json(list)).GetProperty("items").EnumerateArray());
    }

    [Theory]
    [InlineData("GET", "")]
    [InlineData("POST", "")]
    [InlineData("GET", "/00000000-0000-0000-0000-000000000001")]
    [InlineData("PATCH", "/00000000-0000-0000-0000-000000000001")]
    [InlineData("DELETE", "/00000000-0000-0000-0000-000000000001?version=1")]
    public async Task Every_route_requires_authentication(string method, string path)
    {
        using var factory = new TestApiFactory(); using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), $"/api/transactions{path}");
        if (method is "POST" or "PATCH") request.Content = JsonContent.Create(Body(Guid.NewGuid(), Guid.NewGuid(), version: method == "PATCH" ? 1 : null));
        using var result = await client.SendAsync(request); Assert.Equal(HttpStatusCode.Unauthorized, result.StatusCode);
    }

    [Theory]
    [InlineData("limit=0")]
    [InlineData("limit=101")]
    [InlineData("cursor=garbage")]
    [InlineData("transactionType=other")]
    [InlineData("from=2026-10-07&to=2026-10-06")]
    [InlineData("currency=NOT")]
    public async Task Invalid_filters_and_cursor_are_safe_validation(string query)
    {
        using var factory = new TestApiFactory(); using var client = Client(factory);
        using var result = await client.GetAsync($"/api/transactions?{query}"); Assert.Equal(HttpStatusCode.BadRequest, result.StatusCode);
        Assert.Equal("application/problem+json", result.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Pagination_is_stable_by_date_and_id_and_filters_are_combined()
    {
        using var factory = new TestApiFactory(); using var client = Client(factory);
        var (account, category) = await References(client);
        var first = await Create(client, account, category); var second = await Create(client, account, category);
        await Create(client, account, category, "2026-10-05");
        using var page1 = await client.GetAsync("/api/transactions?limit=1"); var p1 = await Json(page1);
        var expected = new[] { first.GetProperty("id").GetString(), second.GetProperty("id").GetString() }.OrderByDescending(x => x, StringComparer.Ordinal).ToArray();
        Assert.Equal(expected[0], p1.GetProperty("items")[0].GetProperty("id").GetString());
        var cursor = p1.GetProperty("nextCursor").GetString(); Assert.Matches("^[A-Za-z0-9_-]+$", cursor!);
        using var page2 = await client.GetAsync($"/api/transactions?limit=1&cursor={cursor}"); var p2 = await Json(page2);
        Assert.Equal(expected[1], p2.GetProperty("items")[0].GetProperty("id").GetString());
        using var page3 = await client.GetAsync($"/api/transactions?limit=1&cursor={p2.GetProperty("nextCursor").GetString()}"); var p3 = await Json(page3);
        Assert.Equal("2026-10-05", p3.GetProperty("items")[0].GetProperty("occurredOn").GetString()); Assert.Equal(JsonValueKind.Null, p3.GetProperty("nextCursor").ValueKind);
        using var filtered = await client.GetAsync($"/api/transactions?accountId={account}&categoryId={category}&transactionType=expense&currency=THB&from=2026-10-06&to=2026-10-06");
        Assert.Equal(2, (await Json(filtered)).GetProperty("items").GetArrayLength());
    }

    [Fact]
    public async Task System_default_category_is_visible_and_update_revalidates_changed_references()
    {
        using var factory = new TestApiFactory(); using var client = Client(factory);
        var (account, category) = await References(client);
        using var categories = await client.GetAsync("/api/categories?type=expense");
        var system = (await Json(categories)).EnumerateArray().First(x => x.GetProperty("isSystemDefault").GetBoolean()).GetProperty("id").GetGuid();
        var created = await Create(client, account, system);
        using var archive = await client.DeleteAsync($"/api/categories/{category}?version=1"); Assert.Equal(HttpStatusCode.OK, archive.StatusCode);
        using var update = await client.PatchAsJsonAsync($"/api/transactions/{created.GetProperty("id").GetString()}", Body(account, category, version: 1));
        Assert.Equal(HttpStatusCode.BadRequest, update.StatusCode);
    }

    private static object Body(Guid accountId, Guid categoryId, string amount = "12.3400000000000000001", string date = "2026-10-06", string type = "expense", string? currency = null, long? version = null) =>
        version is null ? new { accountId, categoryId, amount, occurredOn = date, transactionType = type, currency, note = "Lunch" } :
        (object)new { accountId, categoryId, amount, occurredOn = date, transactionType = type, currency, note = "Lunch", version = version.Value };

    private static async Task<(Guid, Guid)> References(HttpClient client)
    {
        using var account = await client.PostAsJsonAsync("/api/accounts", new { name = "Wallet", type = "cash", currency = "THB", openingBalance = "0" });
        using var category = await client.PostAsJsonAsync("/api/categories", new { name = "Food", transactionType = "expense" });
        Assert.Equal(HttpStatusCode.Created, account.StatusCode); Assert.Equal(HttpStatusCode.Created, category.StatusCode);
        return ((await Json(account)).GetProperty("id").GetGuid(), (await Json(category)).GetProperty("id").GetGuid());
    }

    private static async Task<JsonElement> Create(HttpClient client, Guid account, Guid category, string date = "2026-10-06")
    {
        using var response = await client.PostAsJsonAsync("/api/transactions", Body(account, category, date: date));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode); return await Json(response);
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync()); return document.RootElement.Clone();
    }

    private static HttpClient Client(TestApiFactory factory, string subject = "owner")
    {
        var client = factory.CreateClient();
        var token = new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(issuer: TestApiFactory.Issuer, audience: TestApiFactory.Audience,
            claims: [new Claim("sub", subject)], notBefore: DateTime.UtcNow.AddMinutes(-1), expires: DateTime.UtcNow.AddMinutes(15),
            signingCredentials: new SigningCredentials(TestApiFactory.SigningKey, SecurityAlgorithms.RsaSha256)));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token); return client;
    }
}
