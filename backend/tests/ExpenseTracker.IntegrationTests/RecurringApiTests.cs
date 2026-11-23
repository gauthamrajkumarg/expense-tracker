using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace ExpenseTracker.IntegrationTests;

public sealed class RecurringApiTests
{
    [Fact]
    public async Task Detection_decision_reconciliation_reset_and_isolation_are_versioned()
    {
        using var factory = new TestApiFactory(); using var owner = Client(factory, "owner");
        using var other = Client(factory, "other"); using var anonymous = factory.CreateClient();
        var account = await CreateId(owner, "/api/accounts", new { name = "Wallet", type = "bank", currency = "THB", openingBalance = "0" });
        var category = await CreateId(owner, "/api/categories", new { name = "Plans", transactionType = "expense" });
        foreach (var date in new[] { "2026-01-01", "2026-02-01", "2026-03-01" })
        {
            using var created = await owner.PostAsJsonAsync("/api/transactions", new
            {
                operationId = Guid.NewGuid(),
                accountId = account,
                categoryId = category,
                transactionType = "expense",
                amount = "100",
                occurredOn = date,
                merchant = "Coffee Club"
            });
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        }

        var overview = await owner.GetFromJsonAsync<JsonElement>("/api/recurring-candidates");
        var candidate = overview.GetProperty("likely")[0];
        var fingerprint = candidate.GetProperty("fingerprint").GetString()!;
        Assert.Equal("THB", candidate.GetProperty("currency").GetString());
        Assert.Equal(3, candidate.GetProperty("occurrenceCount").GetInt32());

        using var createdDecision = await owner.PutAsJsonAsync($"/api/recurring-candidates/{fingerprint}/decision", new
        { state = "confirmed", displayName = "Coffee membership", correctedCadence = "quarterly" });
        Assert.Equal(HttpStatusCode.OK, createdDecision.StatusCode);
        Assert.Equal(1, (await Json(createdDecision)).GetProperty("version").GetInt64());
        var reconciled = await owner.GetFromJsonAsync<JsonElement>("/api/recurring-candidates");
        Assert.Equal("Coffee membership", reconciled.GetProperty("confirmed")[0].GetProperty("displayName").GetString());
        Assert.Equal("2026-06-01", reconciled.GetProperty("confirmed")[0].GetProperty("nextExpectedDate").GetString());

        using var missingVersion = await owner.PutAsJsonAsync($"/api/recurring-candidates/{fingerprint}/decision", new { state = "dismissed" });
        Assert.Equal(HttpStatusCode.Conflict, missingVersion.StatusCode);
        using var stale = await owner.PutAsJsonAsync($"/api/recurring-candidates/{fingerprint}/decision", new { state = "dismissed", expectedVersion = 2 });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        using var hidden = await other.PutAsJsonAsync($"/api/recurring-candidates/{fingerprint}/decision", new { state = "confirmed" });
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        using var malformed = await owner.PutAsJsonAsync("/api/recurring-candidates/private-merchant/decision", new { state = "confirmed" });
        Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode);
        Assert.DoesNotContain("Coffee Club", await malformed.Content.ReadAsStringAsync());
        using var denied = await anonymous.GetAsync("/api/recurring-candidates");
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);

        using var reset = await owner.DeleteAsync($"/api/recurring-candidates/{fingerprint}/decision?version=1");
        Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
        Assert.False((await Json(reset)).GetProperty("isActive").GetBoolean());
        Assert.Single((await owner.GetFromJsonAsync<JsonElement>("/api/recurring-candidates")).GetProperty("likely").EnumerateArray());
    }

    private static async Task<Guid> CreateId(HttpClient client, string route, object body)
    {
        using var response = await client.PostAsJsonAsync(route, body); Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await Json(response)).GetProperty("id").GetGuid();
    }
    private static async Task<JsonElement> Json(HttpResponseMessage response)
    { using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync()); return document.RootElement.Clone(); }
    private static HttpClient Client(TestApiFactory factory, string subject)
    {
        var client = factory.CreateClient();
        var token = new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(issuer: TestApiFactory.Issuer,
            audience: TestApiFactory.Audience, claims: [new Claim("sub", subject)], notBefore: DateTime.UtcNow.AddMinutes(-1),
            expires: DateTime.UtcNow.AddMinutes(15), signingCredentials: new SigningCredentials(TestApiFactory.SigningKey, SecurityAlgorithms.RsaSha256)));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token); return client;
    }
}
