using System.Net;
using System.Text;
using ExpenseTracker.Api.Authentication;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using OpenTelemetry;
using Xunit;

namespace ExpenseTracker.IntegrationTests;

public sealed class AuthenticationReadinessTests
{
    [Theory]
    [InlineData("healthy", HealthStatus.Healthy)]
    [InlineData("wrong-issuer", HealthStatus.Unhealthy)]
    [InlineData("redirect", HealthStatus.Unhealthy)]
    [InlineData("foreign-jwks", HealthStatus.Unhealthy)]
    [InlineData("empty-jwks", HealthStatus.Unhealthy)]
    [InlineData("private-fault", HealthStatus.Unhealthy)]
    public async Task FreshExactMetadataAndKeysDetermineReadiness(string scenario, HealthStatus expected)
    {
        using var handler = new ProviderHandler(scenario);
        using var client = new HttpClient(handler);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Authentication:Issuer"] = "https://public.test/realms/expense-tracker",
            ["Authentication:MetadataAddress"] = "https://private.test/realms/expense-tracker/.well-known/openid-configuration"
        }).Build();
        var check = new AuthenticationReadinessHealthCheck(client, configuration);
        var result = await check.CheckHealthAsync(new HealthCheckContext());
        Assert.Equal(expected, result.Status);
        Assert.Null(result.Exception);
        Assert.Empty(result.Data);
        Assert.DoesNotContain("private", result.Description ?? "");
        if (expected == HealthStatus.Healthy)
        {
            handler.Scenario = "private-fault";
            Assert.Equal(HealthStatus.Unhealthy, (await check.CheckHealthAsync(new HealthCheckContext())).Status);
            handler.Scenario = "healthy";
            Assert.Equal(HealthStatus.Healthy, (await check.CheckHealthAsync(new HealthCheckContext())).Status);
            Assert.Equal(5, handler.Calls);
        }
    }

    [Fact]
    public async Task StalledReadinessHasAnOverallDeadline()
    {
        using var handler = new ProviderHandler("stall");
        using var client = new HttpClient(handler);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Authentication:Issuer"] = "https://public.test/realms/expense-tracker",
            ["Authentication:MetadataAddress"] = "https://private.test/realms/expense-tracker/.well-known/openid-configuration"
        }).Build();
        var timer = System.Diagnostics.Stopwatch.StartNew();
        var result = await new AuthenticationReadinessHealthCheck(client, configuration).CheckHealthAsync(new HealthCheckContext());
        Assert.Equal(HealthStatus.Unhealthy, result.Status);
        Assert.InRange(timer.Elapsed.TotalSeconds, 4, 8);
    }

    internal sealed class ProviderHandler(string scenario) : HttpMessageHandler
    {
        public string Scenario { get; set; } = scenario;
        public int Calls { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            Assert.True(Sdk.SuppressInstrumentation);
            Assert.Null(request.Headers.Authorization);
            Assert.Equal("private.test", request.RequestUri!.Host);
            if (Scenario == "stall") await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            if (Scenario == "private-fault") throw new IOException("private-password provider-body subject");
            if (Scenario == "redirect") return new HttpResponseMessage(HttpStatusCode.Redirect);
            var issuer = Scenario == "wrong-issuer" ? "https://evil.test" : "https://public.test/realms/expense-tracker";
            var jwks = Scenario == "foreign-jwks" ? "https://evil.test/certs" : "https://private.test/realms/expense-tracker/protocol/openid-connect/certs";
            var key = TestApiFactory.SigningKey;
            var rsa = key.Rsa.ExportParameters(false);
            var keys = Scenario == "empty-jwks" ? "{\"keys\":[]}" : System.Text.Json.JsonSerializer.Serialize(new { keys = new[] { new { kty = "RSA", kid = key.KeyId, use = "sig", n = Microsoft.IdentityModel.Tokens.Base64UrlEncoder.Encode(rsa.Modulus!), e = Microsoft.IdentityModel.Tokens.Base64UrlEncoder.Encode(rsa.Exponent!) } } });
            var body = request.RequestUri.AbsolutePath.EndsWith("/certs", StringComparison.Ordinal) ? keys : System.Text.Json.JsonSerializer.Serialize(new { issuer, jwks_uri = jwks });
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }
}
