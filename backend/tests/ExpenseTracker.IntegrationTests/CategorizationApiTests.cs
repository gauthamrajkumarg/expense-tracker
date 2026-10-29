using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace ExpenseTracker.IntegrationTests;

public sealed class CategorizationApiTests
{
    private static readonly Guid OtherExpense = Guid.Parse("00000000-0000-0000-0000-000000000004");

    [Fact]
    public async Task Authenticated_lifecycle_is_versioned_and_cross_user_rules_are_hidden()
    {
        using var factory = new TestApiFactory();
        using var owner = Client(factory, "owner");
        using var other = Client(factory, "other");
        using var createdResponse = await owner.PostAsJsonAsync("/api/categorization-rules", new
        {
            name = "Coffee",
            matchField = "merchant",
            matchText = "coffee",
            transactionType = "expense",
            categoryId = OtherExpense,
            priority = 10
        });
        Assert.Equal(HttpStatusCode.Created, createdResponse.StatusCode);
        var created = await createdResponse.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        var id = created.GetProperty("id").GetGuid();

        Assert.Single((await owner.GetFromJsonAsync<System.Text.Json.JsonElement[]>("/api/categorization-rules"))!);
        Assert.Empty((await other.GetFromJsonAsync<System.Text.Json.JsonElement[]>("/api/categorization-rules"))!);
        using var foreign = await other.DeleteAsync($"/api/categorization-rules/{id}?version=1");
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        using var disabled = await owner.DeleteAsync($"/api/categorization-rules/{id}?version=1");
        Assert.Equal(HttpStatusCode.OK, disabled.StatusCode);
        using var stale = await owner.DeleteAsync($"/api/categorization-rules/{id}?version=1");
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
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
