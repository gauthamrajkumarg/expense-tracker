using ExpenseTracker.Infrastructure.Imports;
using System.Security.Cryptography;
using ExpenseTracker.Application.Abstractions;
using ExpenseTracker.Api.Authentication;
using ExpenseTracker.Application.Profiles;
using ExpenseTracker.Application.Accounts;
using ExpenseTracker.Application.Categories;
using ExpenseTracker.Application.Ledger;
using ExpenseTracker.Application.Transactions;
using ExpenseTracker.Application.ExchangeRates;
using ExpenseTracker.Application.Organization;
using ExpenseTracker.Application.Insights;
using ExpenseTracker.Application.Planning;
using ExpenseTracker.Application.Recurring;
using ExpenseTracker.Domain.Planning;
using ExpenseTracker.Infrastructure;
using ExpenseTracker.Testing;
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
    private readonly string? rateFixture;
    private readonly bool liveLedger;

    public TestApiFactory(
        Func<CancellationToken, Task<bool>>? readiness = null,
        IReadOnlyDictionary<string, string?>? configuration = null,
        string? rateFixture = null, bool liveLedger = false)
    {
        this.readiness = readiness ?? (_ => Task.FromResult(true));
        this.rateFixture = rateFixture;
        this.liveLedger = liveLedger;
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
            services.Configure<ImportOptions>(options => { options.WorkerCount = 0; options.CleanupEnabled = false; });
            if (!liveLedger)
            {
                services.RemoveAll<IUserProfileRepository>();
                services.AddSingleton<IUserProfileRepository>(new InMemoryUserProfileRepository());
                services.RemoveAll<IFinancialAccountRepository>();
                services.AddSingleton<IFinancialAccountRepository>(new InMemoryFinancialAccountRepository());
                services.RemoveAll<ICategoryRepository>();
                services.AddSingleton<ICategoryRepository>(new InMemoryCategoryRepository());
                services.RemoveAll<ILedgerWriteCoordinator>();
                services.AddSingleton<ILedgerWriteCoordinator, InMemoryLedgerWriteCoordinator>();
                services.RemoveAll<ITransactionRepository>();
                services.AddSingleton<ITransactionRepository, InMemoryTransactionRepository>();
                services.RemoveAll<ITransactionNormalizationRepository>();
                services.AddSingleton<ITransactionNormalizationRepository, InMemoryTransactionNormalizationRepository>();
                services.RemoveAll<ICategorizationRepository>();
                services.AddSingleton<ICategorizationRepository, InMemoryCategorizationRepository>();
                services.RemoveAll<IRecurringRepository>();
                services.AddSingleton<IRecurringRepository, InMemoryRecurringRepository>();
                services.RemoveAll<IInsightRepository>();
                services.AddSingleton<IInsightRepository, TestInsightRepository>();
                services.RemoveAll<IMonthlyBudgetRepository>();
                services.AddSingleton<IMonthlyBudgetRepository, TestBudgetRepository>();
                services.RemoveAll<IExchangeRateCache>();
                services.AddSingleton<IExchangeRateCache, TestRateCache>();
                if (rateFixture is not null) services.AddDeterministicHistoricalRates(rateFixture);
                services.RemoveAll<ICategoryUsage>();
                services.AddSingleton<ICategoryUsage>(provider => provider.GetRequiredService<ITransactionRepository>());
            }
            services.RemoveAll<IDataStoreReadiness>();
            services.AddSingleton<IDataStoreReadiness>(new TestReadiness(readiness));
            services.RemoveAll<AuthenticationReadinessHealthCheck>();
            services.AddSingleton<AuthenticationReadinessHealthCheck>(provider => new(
                new HttpClient(new ReadinessHandler()), provider.GetRequiredService<IConfiguration>()));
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

    internal sealed class ProtectedEndpointStartupFilter : IStartupFilter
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

    private sealed class TestRateCache : IExchangeRateCache
    {
        private readonly System.Collections.Concurrent.ConcurrentDictionary<HistoricalRateCacheKey, HistoricalRateCacheEntry> entries = new();
        public Task<HistoricalRateCacheEntry?> FindAsync(HistoricalRateCacheKey key, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(entries.GetValueOrDefault(key));
        }
        public Task StoreAsync(HistoricalRateCacheEntry entry, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested(); entries[entry.Key] = entry; return Task.CompletedTask;
        }
    }

    private sealed class TestInsightRepository : IInsightRepository
    {
        public Task<InsightSourceData> ReadAsync(ExpenseTracker.Application.Identity.UserIdentity owner, DateOnly through, CancellationToken ct) =>
            Task.FromResult(new InsightSourceData("THB", [], []));
    }

    private sealed class TestBudgetRepository : IMonthlyBudgetRepository
    {
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, MonthlyBudget> values = new();
        private static string Key(ExpenseTracker.Application.Identity.UserIdentity owner, string month) => $"{owner.Issuer}\0{owner.Subject}\0{month}";
        public Task<MonthlyBudget?> FindAsync(ExpenseTracker.Application.Identity.UserIdentity owner, string month, CancellationToken ct) => Task.FromResult(values.GetValueOrDefault(Key(owner, month)));
        public Task CreateAsync(ExpenseTracker.Application.Identity.UserIdentity owner, MonthlyBudget budget, CancellationToken ct)
        { if (!values.TryAdd(Key(owner, budget.Month), budget)) throw new InvalidOperationException(); return Task.CompletedTask; }
        public Task<bool> TryUpdateAsync(ExpenseTracker.Application.Identity.UserIdentity owner, MonthlyBudget budget, long expectedVersion, CancellationToken ct)
        {
            var key = Key(owner, budget.Month);
            return Task.FromResult(values.TryGetValue(key, out var current) && current.Version == expectedVersion && values.TryUpdate(key, budget, current));
        }
    }

    internal sealed class ReadinessHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var rsa = SigningKey.Rsa.ExportParameters(false);
            var body = request.RequestUri!.AbsolutePath.EndsWith("/certs", StringComparison.Ordinal)
                ? System.Text.Json.JsonSerializer.Serialize(new { keys = new[] { new { kty = "RSA", kid = SigningKey.KeyId, use = "sig", n = Base64UrlEncoder.Encode(rsa.Modulus!), e = Base64UrlEncoder.Encode(rsa.Exponent!) } } })
                : System.Text.Json.JsonSerializer.Serialize(new { issuer = Issuer, jwks_uri = $"{Issuer}/protocol/openid-connect/certs" });
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }
}
