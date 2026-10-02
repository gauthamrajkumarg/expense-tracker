using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using ExpenseTracker.Application.Abstractions;
using ExpenseTracker.Application.Identity;
using Microsoft.Extensions.Options;
using OpenTelemetry;

namespace ExpenseTracker.Infrastructure.Identity;

public sealed class KeycloakSessionRevoker(HttpClient client, IOptions<KeycloakAdminOptions> options) : IIdentitySessionRevoker, IDisposable
{
    public async Task RevokeAllAsync(UserIdentity identity, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        if (!string.Equals(identity.Issuer, settings.Issuer, StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(identity.Subject) || identity.Subject is "." or ".."
            || identity.Subject.Contains('/') || identity.Subject.Contains('\\') || identity.Subject.Any(char.IsControl))
        {
            throw new InvalidOperationException("Identity is outside the configured realm.");
        }

        // Administration URLs include a raw subject. Suppress automatic outbound telemetry.
        using var suppression = SuppressInstrumentationScope.Begin();
        try
        {
            var root = settings.BaseUrl.TrimEnd('/');
            var realm = Uri.EscapeDataString(settings.Realm);
            using var tokenRequest = new HttpRequestMessage(HttpMethod.Post, $"{root}/realms/{realm}/protocol/openid-connect/token")
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "client_credentials",
                    ["client_id"] = settings.ClientId,
                    ["client_secret"] = settings.ClientSecret
                })
            };
            using var tokenResponse = await client.SendAsync(tokenRequest, cancellationToken);
            if (!tokenResponse.IsSuccessStatusCode) throw new InvalidOperationException();
            using var tokens = JsonDocument.Parse(await tokenResponse.Content.ReadAsStringAsync(cancellationToken));
            if (!tokens.RootElement.TryGetProperty("access_token", out var token) || token.ValueKind != JsonValueKind.String
                || string.IsNullOrWhiteSpace(token.GetString())) throw new InvalidOperationException();

            using var logoutRequest = new HttpRequestMessage(HttpMethod.Post,
                $"{root}/admin/realms/{realm}/users/{Uri.EscapeDataString(identity.Subject)}/logout");
            logoutRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.GetString());
            using var logoutResponse = await client.SendAsync(logoutRequest, cancellationToken);
            if (!logoutResponse.IsSuccessStatusCode && logoutResponse.StatusCode != HttpStatusCode.NotFound)
            {
                throw new InvalidOperationException();
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException("Identity session revocation was cancelled.", cancellationToken);
        }
        catch (Exception)
        {
            throw new InvalidOperationException("Identity session revocation failed.");
        }
    }

    public void Dispose() => client.Dispose();
}
