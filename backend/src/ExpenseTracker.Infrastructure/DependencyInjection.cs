using ExpenseTracker.Infrastructure.Imports;
using ExpenseTracker.Application.Imports;
using ExpenseTracker.Infrastructure.Persistence.Imports;
using ExpenseTracker.Application.DemoData;
using ExpenseTracker.Application.Abstractions;
using ExpenseTracker.Application.Accounts;
using ExpenseTracker.Application.Categories;
using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Profiles;
using ExpenseTracker.Application.Ledger;
using ExpenseTracker.Application.Transactions;
using ExpenseTracker.Application.ExchangeRates;
using ExpenseTracker.Application.Organization;
using ExpenseTracker.Application.Insights;
using ExpenseTracker.Application.Planning;
using ExpenseTracker.Application.Exports;
using ExpenseTracker.Application.Recurring;
using ExpenseTracker.Infrastructure.ExchangeRates;
using ExpenseTracker.Infrastructure.Identity;
using ExpenseTracker.Infrastructure.Persistence;
using ExpenseTracker.Infrastructure.Persistence.Ledger;
using ExpenseTracker.Infrastructure.Persistence.Profiles;
using ExpenseTracker.Infrastructure.Persistence.Organization;
using ExpenseTracker.Infrastructure.Persistence.Insights;
using ExpenseTracker.Infrastructure.Persistence.Planning;
using ExpenseTracker.Infrastructure.Persistence.Exports;
using ExpenseTracker.Infrastructure.Persistence.Recurring;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using MongoDB.Driver;
using StackExchange.Redis;

namespace ExpenseTracker.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration,
        bool allowDevelopmentHttp = false)
    {
        services.AddOptions<MongoDbOptions>()
            .Bind(configuration.GetSection(MongoDbOptions.SectionName))
            .Validate(
                options => !string.IsNullOrWhiteSpace(options.ConnectionString),
                "MongoDb:ConnectionString is required.")
            .Validate(
                options => !string.IsNullOrWhiteSpace(options.DatabaseName),
                "MongoDb:DatabaseName is required.")
            .Validate(
                options => string.IsNullOrWhiteSpace(options.ConnectionString)
                    || IsValidConnectionString(options.ConnectionString),
                "MongoDb:ConnectionString is invalid.")
            .ValidateOnStart();

        services.AddSingleton<IMongoClient>(provider =>
        {
            var options = provider.GetRequiredService<IOptions<MongoDbOptions>>().Value;
            return new MongoClient(options.ConnectionString);
        });
        services.AddSingleton<IMongoDatabase>(provider =>
        {
            var options = provider.GetRequiredService<IOptions<MongoDbOptions>>().Value;
            return provider.GetRequiredService<IMongoClient>().GetDatabase(options.DatabaseName);
        });
        services.AddSingleton<IDataStoreReadiness, MongoDbReadiness>();
        services.TryAddSingleton<TimeProvider>(TimeProvider.System);
        services.AddSingleton<IUserProfileRepository, MongoUserProfileRepository>();
        services.AddScoped<UserProfileService>();
        services.AddSingleton<IDemoDataSeeder, DisabledDemoDataSeeder>();
        services.AddSingleton<LedgerIndexes>();
        services.AddSingleton<IExchangeRateCache, MongoExchangeRateCache>();
        services.AddSingleton<IHistoricalExchangeRateProvider, NotConfiguredHistoricalRateProvider>();
        services.AddScoped<MongoLedgerSession>();
        services.AddScoped<ILedgerWriteCoordinator, MongoLedgerWriteCoordinator>();
        services.AddScoped<IFinancialAccountRepository, MongoFinancialAccountRepository>();
        services.AddScoped<ICategoryRepository, MongoCategoryRepository>();
        services.AddScoped<ITransactionRepository, MongoTransactionRepository>();
        services.AddScoped<ICategorizationRepository, MongoCategorizationRepository>();
        services.AddScoped<CategorizationService>();
        services.AddScoped<IInsightRepository, MongoInsightRepository>();
        services.AddScoped<MonthlyInsightService>();
        services.AddScoped<IMonthlyBudgetRepository, MongoMonthlyBudgetRepository>();
        services.AddScoped<MonthlyBudgetService>();
        services.AddScoped<IUserDataExportReader, MongoUserDataExportReader>();
        services.AddScoped<UserDataExportService>();
        services.AddScoped<ICategoryUsage>(provider => provider.GetRequiredService<ITransactionRepository>());
        services.AddScoped<IImportSourceRepository, MongoImportSourceRepository>();
        services.AddScoped<IImportPreparationRepository, MongoImportPreparationRepository>();
        services.AddScoped<IImportDuplicateReader, MongoImportDuplicateReader>();
        services.AddOptions<ImportOptions>().Validate(value => value.WorkerCount is >= 0 and <= 2
            && value.PollInterval > TimeSpan.Zero && value.PollInterval <= TimeSpan.FromSeconds(1)
            && value.RenewalInterval > TimeSpan.Zero && value.RenewalInterval <= TimeSpan.FromSeconds(20)
            && value.CleanupInterval > TimeSpan.Zero && value.CleanupInterval <= TimeSpan.FromMinutes(1),
            "Import worker settings are invalid.").ValidateOnStart();
        services.AddHostedService<ImportWorker>();
        services.AddHostedService<ImportCleanupWorker>();
        services.AddScoped<IImportJobRepository, MongoImportJobRepository>();
        services.AddScoped<ImportJobService>();
        services.AddScoped<ImportJobRunner>();
        services.AddScoped<ImportSourceService>();
        services.AddScoped<ImportPreparationService>();
        services.AddScoped<IImportPreparationAccess>(provider => provider.GetRequiredService<ImportPreparationService>());
        services.AddScoped<FinancialAccountService>();
        services.AddScoped<CategoryService>();
        services.AddScoped<TransactionService>();
        services.AddScoped<ClassificationService>();
        services.AddScoped<IRecurringRepository, MongoRecurringRepository>();
        services.AddScoped<RecurringService>();
        services.AddScoped<TransactionCreationCore>();
        services.AddScoped<IImportExecutionRepository, MongoImportExecutionRepository>();
        services.AddScoped<IImportRowCommitter, ImportRowCommitter>();
        services.AddScoped<ITransactionNormalizationRepository, MongoTransactionNormalizationRepository>();
        services.AddScoped<TransactionNormalizationService>();
        services.AddScoped<ITransactionNormalizationAccess>(provider => provider.GetRequiredService<TransactionNormalizationService>());
        services.AddScoped<TransactionQueries>();
        services.AddScoped<LedgerSummaryQueries>();

        services.AddOptions<KeycloakAdminOptions>()
            .Bind(configuration.GetSection("KeycloakAdmin"))
            .Configure(options => options.Issuer = configuration["Authentication:Issuer"] ?? string.Empty)
            .Validate(options => IsAllowedAdminUrl(options.BaseUrl, allowDevelopmentHttp),
                "KeycloakAdmin:BaseUrl must be an absolute HTTPS URL (HTTP is allowed only in Development), without credentials, query, or fragment.")
            .Validate(options => !string.IsNullOrWhiteSpace(options.Realm)
                && options.Realm.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.')
                && Uri.TryCreate(options.Issuer, UriKind.Absolute, out var issuer)
                && issuer.AbsolutePath.EndsWith($"/realms/{options.Realm}", StringComparison.Ordinal),
                "KeycloakAdmin:Realm must match the configured issuer realm and contain only letters, digits, dots, underscores, or hyphens.")
            .Validate(options => !string.IsNullOrWhiteSpace(options.ClientId), "KeycloakAdmin:ClientId is required.")
            .Validate(options => !string.IsNullOrWhiteSpace(options.ClientSecret), "KeycloakAdmin:ClientSecret is required.")
            .ValidateOnStart();
        services.AddOptions<RedisSessionOptions>()
            .Configure(options => options.ConnectionString = configuration.GetConnectionString("redis") ?? string.Empty)
            .Validate(options => IsValidRedisConnection(options.ConnectionString), "ConnectionStrings:redis must be a valid Redis connection string using database zero.")
            .ValidateOnStart();

        // Dedicated transport avoids automatic HTTP logging/retries of sensitive admin requests.
        services.AddSingleton<IIdentitySessionRevoker>(provider => new KeycloakSessionRevoker(
            new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
            { Timeout = TimeSpan.FromSeconds(10) }, provider.GetRequiredService<IOptions<KeycloakAdminOptions>>()));
        services.AddSingleton<IWebSessionRevoker>(provider => new RedisWebSessionRevoker(
            () =>
            {
                var options = ConfigurationOptions.Parse(provider.GetRequiredService<IOptions<RedisSessionOptions>>().Value.ConnectionString);
                options.AbortOnConnectFail = false;
                options.ConnectRetry = 0;
                options.ConnectTimeout = 5_000;
                options.AsyncTimeout = 5_000;
                return ConnectionMultiplexer.Connect(options);
            }, provider.GetRequiredService<IOptions<KeycloakAdminOptions>>()));
        services.AddScoped<GlobalLogoutCoordinator>();

        return services;
    }

    public static IServiceCollection AddLocalDemoData(this IServiceCollection services, IConfiguration configuration, string environmentName)
    {
        services.AddOptions<DemoDataOptions>()
            .Configure(options =>
            {
                var raw = configuration["DemoData:Enabled"];
                if (raw is not null && !bool.TryParse(raw, out _))
                    throw new InvalidOperationException("DemoData:Enabled must be true or false.");
                options.Enabled = raw is not null && bool.Parse(raw);
            })
            .Validate(options => !options.Enabled || environmentName is "Development" or "Test" or "Testing" or "IntegrationTest",
                "Demo data is allowed only in Development or automated-test environments.")
            .ValidateOnStart();
        services.AddScoped<IDemoSeedRepository, MongoDemoSeedRepository>();
        services.AddScoped<DemoDataSeeder>();
        services.Replace(ServiceDescriptor.Scoped<IDemoDataSeeder>(provider =>
            provider.GetRequiredService<IOptions<DemoDataOptions>>().Value.Enabled
                ? provider.GetRequiredService<DemoDataSeeder>() : new DisabledDemoDataSeeder()));
        return services;
    }

    public static IServiceCollection AddDeterministicHistoricalRates(this IServiceCollection services, string fixtureJson)
    {
        // Parse at composition time so malformed/version-mismatched fixtures fail startup.
        _ = new DeterministicRateFixture(fixtureJson);
        services.Replace(ServiceDescriptor.Singleton<IHistoricalExchangeRateProvider>(provider =>
            new DeterministicHistoricalRateProvider(new DeterministicRateOptions { FixtureJson = fixtureJson },
                provider.GetRequiredService<TimeProvider>())));
        return services;
    }

    private static bool IsAllowedAdminUrl(string value, bool allowDevelopmentHttp) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttps || (allowDevelopmentHttp && uri.Scheme == Uri.UriSchemeHttp))
        && string.IsNullOrEmpty(uri.UserInfo) && string.IsNullOrEmpty(uri.Query) && string.IsNullOrEmpty(uri.Fragment);

    private static bool IsValidRedisConnection(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        try
        {
            var options = ConfigurationOptions.Parse(value);
            return options.EndPoints.Count > 0 && (options.DefaultDatabase is null or 0);
        }
        catch (Exception error) when (error is ArgumentException or FormatException)
        {
            return false;
        }
    }

    private static bool IsValidConnectionString(string connectionString)
    {
        try
        {
            _ = MongoUrl.Create(connectionString);
            return true;
        }
        catch (Exception error) when (error is ArgumentException or FormatException or MongoException)
        {
            return false;
        }
    }
}
