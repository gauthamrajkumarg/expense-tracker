using ExpenseTracker.Application.Imports;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace ExpenseTracker.Infrastructure.Imports;

public sealed class ImportCleanupWorker(IServiceScopeFactory scopes, IOptions<ImportOptions> options) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.CleanupEnabled) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                deadline.CancelAfter(TimeSpan.FromSeconds(30));
                await scope.ServiceProvider.GetRequiredService<IImportJobRepository>().CleanupExpiredAsync(deadline.Token);
                ImportWorkerTelemetry.Record("cleanup", "finished");
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception) { ImportWorkerTelemetry.Record("cleanup", "unavailable"); }
            try { await Task.Delay(options.Value.CleanupInterval, stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
        }
    }
}
