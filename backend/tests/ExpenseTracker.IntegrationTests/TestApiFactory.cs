using System.Security.Cryptography;
using ExpenseTracker.Application.Abstractions;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace ExpenseTracker.IntegrationTests;

internal sealed class TestApiFactory : WebApplicationFactory<Program>
{
    public const string Issuer = "https://identity.example.test/realms/expense-tracker";
    public const string MetadataIssuer = "https://internal-identity.example.test/realms/expense-tracker";
    public const string Audience = "expense-tracker-api";
    public const string ProtectedEndpoint = "/test/identity";
    public static RsaSecurityKey SigningKey { get; } = new(RSA.Create(2048)) { KeyId = "integration-tests" };

    private readonly Func<CancellationToken, Task<bool>> readiness;
    private readonly IReadOnlyDictionary<string, string?> configuration;

    public TestApiFactory(
        Func<CancellationToken, Task<bool>>? readiness = null,
        IReadOnlyDictionary<string, string?>? configuration = null)
    {
        this.readiness = readiness ?? (_ => Task.FromResult(true));
        this.configuration = configuration ?? new Dictionary<string, string?>
        {
            ["MongoDb:ConnectionString"] = "mongodb://localhost:27017",
            ["MongoDb:DatabaseName"] = "expense_tracker_test"
        };
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Production");
        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Authentication:Issuer"] = Issuer,
                ["Authentication:MetadataAddress"] = $"{MetadataIssuer}/.well-known/openid-configuration",
                ["Authentication:Audience"] = Audience,
                ["KeycloakAdmin:BaseUrl"] = "https://internal-identity.example.test",
                ["KeycloakAdmin:Realm"] = "expense-tracker",
                ["KeycloakAdmin:ClientId"] = "test-session-admin",
                ["KeycloakAdmin:ClientSecret"] = "test-only-client-secret",
                ["ConnectionStrings:redis"] = "localhost:6379"
            });
            config.AddInMemoryCollection(configuration);
        });
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IDataStoreReadiness>();
            services.AddSingleton<IDataStoreReadiness>(new TestReadiness(readiness));
            services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                // Replace only external discovery; preserve the runtime token-validation rules.
                var metadata = new OpenIdConnectConfiguration { Issuer = MetadataIssuer };
                metadata.SigningKeys.Add(new RsaSecurityKey(SigningKey.Rsa.ExportParameters(false)) { KeyId = SigningKey.KeyId });
                options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(metadata);
            });
            services.AddSingleton<IStartupFilter, ProtectedEndpointStartupFilter>();
        });
    }

    private sealed class ProtectedEndpointStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.UseRouting();
            next(app);
            app.UseEndpoints(endpoints => endpoints.MapGet(ProtectedEndpoint, async context =>
            {
                var identity = context.RequestServices.GetRequiredService<ICurrentUser>().RequireIdentity();
                await context.Response.WriteAsJsonAsync(identity);
            }).RequireAuthorization("AuthenticatedUser").ExcludeFromDescription());
        };
    }

    private sealed class TestReadiness(Func<CancellationToken, Task<bool>> check) : IDataStoreReadiness
    {
        public Task<bool> CheckAsync(CancellationToken cancellationToken) => check(cancellationToken);
    }
}

