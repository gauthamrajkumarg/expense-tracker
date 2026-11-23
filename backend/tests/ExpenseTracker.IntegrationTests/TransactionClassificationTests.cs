using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace ExpenseTracker.IntegrationTests;

public sealed class TransactionClassificationTests
{
    [Fact]
    public async Task Classification_history_and_reversal_are_owned_versioned_and_atomic()
    {
        using var factory = new TestApiFactory();
        using var owner = Client(factory, "owner");
        using var other = Client(factory, "other");
        using var anonymous = factory.CreateClient();
        var account = await CreateId(owner, "/api/accounts", new { name = "Wallet", type = "cash", currency = "THB", openingBalance = "0" });
        var food = await CreateId(owner, "/api/categories", new { name = "Meals", transactionType = "expense" });
        var travel = await CreateId(owner, "/api/categories", new { name = "Travel", transactionType = "expense" });
        using var create = await owner.PostAsJsonAsync("/api/transactions", new
        {
            operationId = Guid.NewGuid(),
            accountId = account,
            categoryId = food,
            transactionType = "expense",
            amount = "20",
            occurredOn = "2026-11-21"
        });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var transactionId = (await Json(create)).GetProperty("id").GetGuid();

        using var update = await owner.PatchAsJsonAsync($"/api/transactions/{transactionId}/classification", new
        {
            categoryId = travel,
            isTaxDeductible = true,
            isReimbursable = true,
            version = 1,
            note = "Client trip"
        });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        var changed = await Json(update);
        Assert.True(changed.GetProperty("isTaxDeductible").GetBoolean());
        Assert.Equal("manual", changed.GetProperty("categoryAssignmentSource").GetString());
        Assert.Equal(1, changed.GetProperty("correctionCount").GetInt32());

        using var historyResponse = await owner.GetAsync($"/api/transactions/{transactionId}/corrections?limit=1");
        historyResponse.EnsureSuccessStatusCode();
        var correction = (await Json(historyResponse)).GetProperty("items")[0];
        var correctionId = correction.GetProperty("id").GetGuid();
        Assert.Equal("Client trip", correction.GetProperty("note").GetString());

        using var stale = await owner.PatchAsJsonAsync($"/api/transactions/{transactionId}/classification", new
        {
            categoryId = food,
            isTaxDeductible = false,
            isReimbursable = false,
            version = 1
        });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        using var invalid = await owner.PatchAsJsonAsync($"/api/transactions/{transactionId}/classification", new
        {
            categoryId = travel,
            isTaxDeductible = true,
            isReimbursable = true,
            version = 2
        });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var hidden = await other.GetAsync($"/api/transactions/{transactionId}/corrections");
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        using var denied = await anonymous.GetAsync($"/api/transactions/{transactionId}/corrections");
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);

        using var reverse = await owner.PostAsJsonAsync(
            $"/api/transactions/{transactionId}/corrections/{correctionId}/reverse", new { version = 2, note = "Undo" });
        Assert.Equal(HttpStatusCode.OK, reverse.StatusCode);
        var restored = await Json(reverse);
        Assert.Equal(food, restored.GetProperty("categoryId").GetGuid());
        Assert.False(restored.GetProperty("isTaxDeductible").GetBoolean());
        Assert.Equal(2, restored.GetProperty("correctionCount").GetInt32());

        using var repeated = await owner.PostAsJsonAsync(
            $"/api/transactions/{transactionId}/corrections/{correctionId}/reverse", new { version = 3 });
        Assert.Equal(HttpStatusCode.Conflict, repeated.StatusCode);
    }

    private static async Task<Guid> CreateId(HttpClient client, string route, object body)
    {
        using var response = await client.PostAsJsonAsync(route, body);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await Json(response)).GetProperty("id").GetGuid();
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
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
