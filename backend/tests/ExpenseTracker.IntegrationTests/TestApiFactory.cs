using ExpenseTracker.Application.Abstractions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ExpenseTracker.IntegrationTests;

internal sealed class TestApiFactory : WebApplicationFactory<Program>
{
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
            config.AddInMemoryCollection(configuration));
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IDataStoreReadiness>();
            services.AddSingleton<IDataStoreReadiness>(new TestReadiness(readiness));
        });
    }

    private sealed class TestReadiness(Func<CancellationToken, Task<bool>> check) : IDataStoreReadiness
    {
        public Task<bool> CheckAsync(CancellationToken cancellationToken) => check(cancellationToken);
    }
}

