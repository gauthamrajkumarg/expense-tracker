using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using ExpenseTracker.Api.Authentication;
using ExpenseTracker.Application.Identity;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace ExpenseTracker.IntegrationTests;

public sealed class AuthenticationTests
{
    [Theory]
    [InlineData("missing")]
    [InlineData("expired")]
    [InlineData("wrong-signature")]
    [InlineData("wrong-issuer")]
    [InlineData("metadata-issuer")]
    [InlineData("wrong-audience")]
    [InlineData("audience-trailing-slash")]
    [InlineData("missing-subject")]
    [InlineData("blank-subject")]
    [InlineData("missing-issuer")]
    [InlineData("missing-expiry")]
    [InlineData("not-yet-valid")]
    [InlineData("unsigned")]
    public async Task InvalidTokenIsUnauthorized(string scenario)
    {
        using var factory = new TestApiFactory();
        using var client = factory.CreateClient();
        using var otherKey = RSA.Create(2048);
        var now = DateTime.UtcNow;
        if (scenario != "missing")
        {
            var token = CreateToken(
                issuer: scenario switch
                {
                    "wrong-issuer" => "https://untrusted.example.test/realms/expense-tracker",
                    "metadata-issuer" => TestApiFactory.MetadataIssuer,
                    "missing-issuer" => null,
                    _ => TestApiFactory.Issuer
                },
                audience: scenario switch
                {
                    "wrong-audience" => "other-api",
                    "audience-trailing-slash" => "expense-tracker-api/",
                    _ => TestApiFactory.Audience
                },
                subject: scenario switch { "missing-subject" => null, "blank-subject" => " ", _ => "stable-user-42" },
                expires: scenario == "expired" ? now.AddMinutes(-1) : now.AddMinutes(15),
                notBefore: scenario == "not-yet-valid" ? now.AddMinutes(5) : now.AddMinutes(-10),
                signingKey: scenario == "wrong-signature" ? new RsaSecurityKey(otherKey) : TestApiFactory.SigningKey,
                includeExpiry: scenario != "missing-expiry",
                unsigned: scenario == "unsigned");
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        using var response = await client.GetAsync(TestApiFactory.ProtectedEndpoint);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains(response.Headers.WwwAuthenticate, value => value.Scheme == "Bearer");
    }

    [Fact]
    public async Task ValidTokenMapsExactIssuerAndSubject()
    {
        using var factory = new TestApiFactory();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", CreateToken());
        // Client identity headers cannot alter ownership.
        client.DefaultRequestHeaders.Add("X-User-Id", "different-user");

        using var response = await client.GetAsync(TestApiFactory.ProtectedEndpoint);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var identity = await response.Content.ReadFromJsonAsync<UserIdentity>();
        Assert.Equal(new UserIdentity("https://identity.example.test/realms/expense-tracker", "stable-user-42"), identity);
    }

    [Fact]
    public async Task TestEndpointIsExcludedFromOpenApi()
    {
        using var factory = new TestApiFactory().WithWebHostBuilder(builder => builder.UseEnvironment("Development"));
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/openapi/v1.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.False(document.RootElement.GetProperty("paths").TryGetProperty("/test/identity", out _));
    }

    [Fact]
    public async Task ProductionApplicationHasNoTestEndpoint()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["MongoDb:ConnectionString"] = "mongodb://localhost:27017",
                    ["MongoDb:DatabaseName"] = "expense_tracker_test",
                    ["Authentication:Issuer"] = TestApiFactory.Issuer,
                    ["Authentication:MetadataAddress"] = $"{TestApiFactory.MetadataIssuer}/.well-known/openid-configuration",
                    ["Authentication:Audience"] = TestApiFactory.Audience,
                    ["KeycloakAdmin:BaseUrl"] = "https://internal-identity.example.test",
                    ["KeycloakAdmin:Realm"] = "expense-tracker",
                    ["KeycloakAdmin:ClientId"] = "test-session-admin",
                    ["KeycloakAdmin:ClientSecret"] = "test-only-client-secret",
                    ["ConnectionStrings:redis"] = "localhost:6379"
                }));
        });
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/test/identity");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData(null, "subject")]
    [InlineData("", "subject")]
    [InlineData(" ", "subject")]
    [InlineData("issuer", null)]
    [InlineData("issuer", "")]
    [InlineData("issuer", " ")]
    public void CurrentUserRejectsMissingStableClaimsWithoutProfileFallback(string? issuer, string? subject)
    {
        var claims = new List<Claim> { new("email", "person@example.test"), new("preferred_username", "person") };
        if (issuer is not null) claims.Add(new Claim("iss", issuer));
        if (subject is not null) claims.Add(new Claim("sub", subject));
        var accessor = new HttpContextAccessor
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Bearer")) }
        };

        Assert.Throws<UnauthorizedAccessException>(() => new HttpCurrentUser(accessor).RequireIdentity());
    }

    [Fact]
    public void CurrentUserRejectsUnauthenticatedClaims()
    {
        var accessor = new HttpContextAccessor
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("iss", "issuer"), new Claim("sub", "subject") }))
            }
        };

        Assert.Throws<UnauthorizedAccessException>(() => new HttpCurrentUser(accessor).RequireIdentity());
    }

    [Fact]
    public void CurrentUserRejectsMissingHttpContext()
    {
        Assert.Throws<UnauthorizedAccessException>(() => new HttpCurrentUser(new HttpContextAccessor()).RequireIdentity());
    }

    [Theory]
    [InlineData("Authentication:Issuer", "")]
    [InlineData("Authentication:Audience", " ")]
    [InlineData("Authentication:MetadataAddress", "")]
    [InlineData("Authentication:Issuer", "not-a-url")]
    [InlineData("Authentication:MetadataAddress", "https://user:private-password@identity.example.test/discovery")]
    [InlineData("Authentication:MetadataAddress", "http://identity.example.test/discovery")]
    [InlineData("Authentication:Issuer", "http://identity.example.test/realm")]
    public void InvalidAuthenticationSettingsFailStartupSafely(string key, string value)
    {
        using var factory = new TestApiFactory(configuration: new Dictionary<string, string?>
        {
            ["MongoDb:ConnectionString"] = "mongodb://localhost:27017",
            ["MongoDb:DatabaseName"] = "expense_tracker_test",
            [key] = value
        });

        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains(key, error.ToString());
        Assert.DoesNotContain("private-password", error.ToString());
    }

    [Fact]
    public async Task DevelopmentAllowsLocalHttpMetadata()
    {
        using var factory = new TestApiFactory(configuration: new Dictionary<string, string?>
        {
            ["MongoDb:ConnectionString"] = "mongodb://localhost:27017",
            ["MongoDb:DatabaseName"] = "expense_tracker_test",
            ["Authentication:Issuer"] = "http://localhost:8080/realms/expense-tracker",
            ["Authentication:MetadataAddress"] = "http://keycloak:8080/realms/expense-tracker/.well-known/openid-configuration"
        }).WithWebHostBuilder(builder => builder.UseEnvironment("Development"));
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            CreateToken(issuer: "http://localhost:8080/realms/expense-tracker"));

        using var response = await client.GetAsync(TestApiFactory.ProtectedEndpoint);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static string CreateToken(
        string? issuer = TestApiFactory.Issuer,
        string audience = TestApiFactory.Audience,
        string? subject = "stable-user-42",
        DateTime? expires = null,
        DateTime? notBefore = null,
        SecurityKey? signingKey = null,
        bool includeExpiry = true,
        bool unsigned = false)
    {
        var claims = new List<Claim> { new("email", "mutable@example.test"), new("preferred_username", "mutable-name") };
        if (subject is not null) claims.Add(new Claim("sub", subject));
        var token = new JwtSecurityToken(
            issuer: issuer,
            audience: audience,
            claims: claims,
            notBefore: notBefore ?? DateTime.UtcNow.AddMinutes(-1),
            expires: includeExpiry ? expires ?? DateTime.UtcNow.AddMinutes(15) : null,
            signingCredentials: unsigned ? null : new SigningCredentials(signingKey ?? TestApiFactory.SigningKey, SecurityAlgorithms.RsaSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
