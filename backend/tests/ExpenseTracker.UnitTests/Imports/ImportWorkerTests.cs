using ExpenseTracker.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;
namespace ExpenseTracker.UnitTests.Imports;

public sealed class ImportWorkerTests
{
    [Fact]
    public async Task Default_workers_start_and_stop_promptly_with_unavailable_database()
    {
        await using var services = new ServiceCollection().AddInfrastructure(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        { ["MongoDb:ConnectionString"] = "mongodb://127.0.0.1:1/?serverSelectionTimeoutMS=200", ["MongoDb:DatabaseName"] = "synthetic_unavailable" }).Build()).BuildServiceProvider();
        var workers = services.GetServices<IHostedService>().ToArray(); Assert.Equal(2, workers.Length);
        await Task.WhenAll(workers.Select(worker => worker.StartAsync(default))).WaitAsync(TimeSpan.FromSeconds(1));
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        await Task.WhenAll(workers.Select(worker => worker.StopAsync(stop.Token)));
    }
}
