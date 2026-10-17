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
    public async Task Keyed_create_replays_original_result_after_edit_delete_and_reference_archive()
    {
        using var factory = new TestApiFactory(); using var client = Client(factory);
        var (account, category) = await References(client);
        var operationId = Guid.NewGuid();
        var body = new { operationId, accountId = account, categoryId = category, transactionType = "expense", amount = "12", occurredOn = "2026-10-06" };
        using var first = await client.PostAsJsonAsync("/api/transactions", body);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var original = await first.Content.ReadAsStringAsync(); var id = (await Json(first)).GetProperty("id").GetGuid();
        using var replay = await client.PostAsJsonAsync("/api/transactions", body);
        Assert.Equal(HttpStatusCode.Created, replay.StatusCode); Assert.Equal(original, await replay.Content.ReadAsStringAsync());
        using var edit = await client.PatchAsJsonAsync($"/api/transactions/{id}", Body(account, category, amount: "30", version: 1));
        Assert.Equal(HttpStatusCode.OK, edit.StatusCode);
        using var delete = await client.DeleteAsync($"/api/transactions/{id}?version=2"); Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        using var archive = await client.DeleteAsync($"/api/accounts/{account}?version=1"); Assert.Equal(HttpStatusCode.OK, archive.StatusCode);
        using var replayAfterDelete = await client.PostAsJsonAsync("/api/transactions", body);
        Assert.Equal(HttpStatusCode.Created, replayAfterDelete.StatusCode); Assert.Equal(original, await replayAfterDelete.Content.ReadAsStringAsync());
        using var list = await client.GetAsync("/api/transactions"); Assert.Empty((await Json(list)).GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task Key_conflict_is_409_while_new_keys_and_other_owners_allow_identical_transactions()
    {
        using var factory = new TestApiFactory(); using var client = Client(factory); using var other = Client(factory, "other");
        var (account, category) = await References(client); var (otherAccount, otherCategory) = await References(other);
        var operationId = Guid.NewGuid();
        object BodyWithKey(Guid key, Guid accountId, Guid categoryId, string amount = "12") => new { operationId = key, accountId, categoryId, transactionType = "expense", amount, occurredOn = "2026-10-06" };
        using var first = await client.PostAsJsonAsync("/api/transactions", BodyWithKey(operationId, account, category));
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        using var conflict = await client.PostAsJsonAsync("/api/transactions", BodyWithKey(operationId, account, category, "13"));
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        using var invalidConflict = await client.PostAsJsonAsync("/api/transactions", BodyWithKey(operationId, account, category, "invalid"));
        Assert.Equal(HttpStatusCode.Conflict, invalidConflict.StatusCode);
        using var identical = await client.PostAsJsonAsync("/api/transactions", BodyWithKey(Guid.NewGuid(), account, category));
        Assert.Equal(HttpStatusCode.Created, identical.StatusCode); Assert.NotEqual((await Json(first)).GetProperty("id"), (await Json(identical)).GetProperty("id"));
        using var isolated = await other.PostAsJsonAsync("/api/transactions", BodyWithKey(operationId, otherAccount, otherCategory));
        Assert.Equal(HttpStatusCode.Created, isolated.StatusCode);
        using var list = await client.GetAsync("/api/transactions"); Assert.Equal(2, (await Json(list)).GetProperty("items").GetArrayLength());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    [InlineData("invalid")]
    public async Task Create_requires_a_nonempty_operation_uuid(string? operationId)
    {
        using var factory = new TestApiFactory(); using var client = Client(factory);
        var (account, category) = await References(client);
        var body = new Dictionary<string, object> { ["accountId"] = account, ["categoryId"] = category, ["transactionType"] = "expense", ["amount"] = "12", ["occurredOn"] = "2026-10-06" };
        if (operationId is not null) body["operationId"] = operationId;
        using var response = await client.PostAsJsonAsync("/api/transactions", body);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var list = await client.GetAsync("/api/transactions"); Assert.Empty((await Json(list)).GetProperty("items").EnumerateArray());
    }

    [Theory]
    [InlineData("from", "2026-02-30")]
    [InlineData("to", "private-date")]
    public async Task Malformed_filter_dates_have_safe_field_errors(string field, string value)
    {
        using var factory = new TestApiFactory(); using var client = Client(factory);
        using var response = await client.GetAsync($"/api/transactions?{field}={value}");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await Json(response)).GetProperty("errors").TryGetProperty(field, out _));
        Assert.DoesNotContain(value, await response.Content.ReadAsStringAsync());
    }
    [Fact]
    public async Task Merchant_and_note_are_independent_and_query_is_literal_owned_and_paginated()
    {
        using var factory = new TestApiFactory(); using var client = Client(factory); using var other = Client(factory, "other");
        var (account, category) = await References(client);
        foreach (var date in new[] { "2026-10-06", "2026-10-05" })
        {
            using var created = await client.PostAsJsonAsync("/api/transactions", new { operationId = Guid.NewGuid(), accountId = account, categoryId = category, transactionType = "expense", amount = "3", occurredOn = date, merchant = "  Café   North  ", note = "Receipt [42]" });
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            var item = await Json(created); Assert.Equal("Café   North", item.GetProperty("merchant").GetString()); Assert.Equal("Receipt [42]", item.GetProperty("note").GetString());
            using var get = await client.GetAsync($"/api/transactions/{item.GetProperty("id").GetString()}"); Assert.Equal("Café   North", (await Json(get)).GetProperty("merchant").GetString());
        }
        await Create(client, account, category);
        using var first = await client.GetAsync("/api/transactions?query=caf%C3%A9%20north&limit=1"); var page = await Json(first);
        Assert.Single(page.GetProperty("items").EnumerateArray()); Assert.Equal("2026-10-06", page.GetProperty("items")[0].GetProperty("occurredOn").GetString());
        using var next = await client.GetAsync($"/api/transactions?query=caf%C3%A9%20north&limit=1&cursor={page.GetProperty("nextCursor").GetString()}");
        Assert.Equal("2026-10-05", (await Json(next)).GetProperty("items")[0].GetProperty("occurredOn").GetString());
        using var note = await client.GetAsync("/api/transactions?query=%5B42%5D"); Assert.Equal(2, (await Json(note)).GetProperty("items").GetArrayLength());
        using var literal = await client.GetAsync("/api/transactions?query=.*"); Assert.Empty((await Json(literal)).GetProperty("items").EnumerateArray());
        using var isolated = await other.GetAsync("/api/transactions?query=caf%C3%A9"); Assert.Empty((await Json(isolated)).GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task Query_is_bounded_with_field_validation_instead_of_ignored()
    {
        using var factory = new TestApiFactory(); using var client = Client(factory);
        foreach (var query in new[] { new string('x', 101), "bad\nquery" })
        {
            using var result = await client.GetAsync($"/api/transactions?query={Uri.EscapeDataString(query)}");
            Assert.Equal(HttpStatusCode.BadRequest, result.StatusCode); Assert.True((await Json(result)).GetProperty("errors").TryGetProperty("query", out _));
        }
    }

    [Fact]
    public async Task Summary_covers_all_live_owner_data_and_keeps_each_account_separate()
    {
        using var factory = new TestApiFactory(); using var client = Client(factory); using var other = Client(factory, "other");
        var (account, category) = await References(client);
        for (var i = 0; i < 102; i++)
        {
            using var created = await client.PostAsJsonAsync("/api/transactions", Body(account, category, amount: "0.5")); Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        }
        using var income = await client.PostAsJsonAsync("/api/transactions", Body(account, Guid.Parse("00000000-0000-0000-0000-000000000001"), amount: "100", type: "income")); Assert.Equal(HttpStatusCode.Created, income.StatusCode);
        var deleted = await Create(client, account, category); using var remove = await client.DeleteAsync($"/api/transactions/{deleted.GetProperty("id").GetString()}?version=1"); Assert.Equal(HttpStatusCode.NoContent, remove.StatusCode);
        using var dollarAccount = await client.PostAsJsonAsync("/api/accounts", new { name = "Dollar bank", type = "bank", currency = "USD", openingBalance = "10.25" }); Assert.Equal(HttpStatusCode.Created, dollarAccount.StatusCode);
        using var result = await client.GetAsync("/api/transactions/summary"); Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        var summaries = (await Json(result)).GetProperty("accounts").EnumerateArray().ToArray(); Assert.Equal(2, summaries.Length);
        var baht = summaries.Single(x => x.GetProperty("accountId").GetGuid() == account);
        Assert.Equal("THB", baht.GetProperty("currency").GetString()); Assert.Equal("100", baht.GetProperty("income").GetString()); Assert.Equal("51", baht.GetProperty("expense").GetString()); Assert.Equal("49", baht.GetProperty("available").GetString());
        Assert.Equal("10.25", summaries.Single(x => x.GetProperty("currency").GetString() == "USD").GetProperty("available").GetString());
        using var isolated = await other.GetAsync("/api/transactions/summary"); Assert.Empty((await Json(isolated)).GetProperty("accounts").EnumerateArray());
        using var anonymous = factory.CreateClient(); using var denied = await anonymous.GetAsync("/api/transactions/summary"); Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
    }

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

    [Fact]
    public async Task Historical_transaction_can_be_edited_without_replacing_its_archived_references()
    {
        using var factory = new TestApiFactory();
        using var client = Client(factory);
        var (account, category) = await References(client);
        var created = await Create(client, account, category);
        using var archiveAccount = await client.DeleteAsync($"/api/accounts/{account}?version=1");
        using var archiveCategory = await client.DeleteAsync($"/api/categories/{category}?version=1");
        Assert.Equal(HttpStatusCode.OK, archiveAccount.StatusCode);
        Assert.Equal(HttpStatusCode.OK, archiveCategory.StatusCode);

        using var update = await client.PatchAsJsonAsync(
            $"/api/transactions/{created.GetProperty("id").GetString()}",
            Body(account, category, amount: "15", version: 1));

        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        Assert.Equal("15", (await Json(update)).GetProperty("amount").GetString());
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
        version is null ? new { operationId = Guid.NewGuid(), accountId, categoryId, amount, occurredOn = date, transactionType = type, currency, note = "Lunch" } :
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
