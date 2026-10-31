using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace ExpenseTracker.IntegrationTests;

public sealed class InsightApiTests
{
    [Fact]
    public async Task Budget_is_owner_scoped_versioned_and_monthly_insight_serializes_decimals_as_strings()
    {
        using var factory = new TestApiFactory();
        using var owner = Client(factory, "owner");
        using var other = Client(factory, "other");
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync("/api/profile")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.PutAsJsonAsync("/api/profile", new { displayName = "Owner", homeCurrency = "THB", version = 1 })).StatusCode);
        using var put = await owner.PutAsJsonAsync("/api/budgets/2026-10", new { amount = "500.25", version = (long?)null });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        var created = await put.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        Assert.Equal("500.25", created.GetProperty("amount").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync("/api/budgets/2026-10")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PutAsJsonAsync("/api/budgets/2026-10", new { amount = "600", version = 0 })).StatusCode);
        var insight = await owner.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/insights/monthly?month=2026-10&runwayExpense=100");
        Assert.Equal("0", insight.GetProperty("income").GetString());
        Assert.Equal("0", insight.GetProperty("runway").GetProperty("liquidBalance").GetString());
    }

    private static HttpClient Client(TestApiFactory factory, string subject)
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
