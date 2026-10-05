using System.Text.Json;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.IdentityModel.Tokens;
using OpenTelemetry;

namespace ExpenseTracker.Api.Authentication;

public sealed class AuthenticationReadinessHealthCheck(HttpClient client, IConfiguration configuration) : IHealthCheck, IDisposable
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));
        using var suppression = SuppressInstrumentationScope.Begin();
        try
        {
            var issuer = configuration["Authentication:Issuer"]!;
            var metadataAddress = new Uri(configuration["Authentication:MetadataAddress"]!);
            using var metadata = await GetJsonAsync(metadataAddress, deadline.Token);
            var root = metadata.RootElement;
            if (root.GetProperty("issuer").GetString() != issuer) return HealthCheckResult.Unhealthy();
            var publicKeys = new Uri($"{issuer}/protocol/openid-connect/certs");
            var privateKeys = new Uri(metadataAddress, publicKeys.AbsolutePath);
            var advertisedKeys = root.GetProperty("jwks_uri").GetString();
            if (advertisedKeys != publicKeys.AbsoluteUri && advertisedKeys != privateKeys.AbsoluteUri)
                return HealthCheckResult.Unhealthy();
            using var keys = await GetJsonAsync(privateKeys, deadline.Token);
            var keySet = new JsonWebKeySet(keys.RootElement.GetRawText());
            if (keySet.GetSigningKeys().Count == 0) return HealthCheckResult.Unhealthy();
            return HealthCheckResult.Healthy();
        }
        catch
        {
            // Dependency details/URIs must not reach health logs or public diagnostics.
            return HealthCheckResult.Unhealthy();
        }
    }

    private async Task<JsonDocument> GetJsonAsync(Uri address, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, address);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (response.StatusCode != System.Net.HttpStatusCode.OK) throw new InvalidOperationException();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var buffer = new MemoryStream();
        var chunk = new byte[4096];
        int count;
        while ((count = await stream.ReadAsync(chunk, cancellationToken)) != 0)
        {
            if (buffer.Length + count > 65_536) throw new InvalidOperationException();
            buffer.Write(chunk, 0, count);
        }
        return JsonDocument.Parse(buffer.ToArray());
    }

    public void Dispose() => client.Dispose();
}
