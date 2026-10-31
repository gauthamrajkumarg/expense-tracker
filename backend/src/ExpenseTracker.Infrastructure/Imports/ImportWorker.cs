using ExpenseTracker.Application.Imports;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace ExpenseTracker.Infrastructure.Imports;

public sealed class ImportWorker(IServiceScopeFactory scopes, IOptions<ImportOptions> options) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.WhenAll(Enumerable.Range(0, options.Value.WorkerCount).Select(_ => Work(stoppingToken)));
    private async Task Work(CancellationToken stoppingToken)
    {
        var workerId = Guid.NewGuid();
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                ImportJobLease? lease;
                using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken))
                {
                    deadline.CancelAfter(TimeSpan.FromSeconds(5));
                    lease = await scope.ServiceProvider.GetRequiredService<IImportJobRepository>().TryClaimNextAsync(workerId, deadline.Token);
                }
                if (lease is not null)
                {
                    await RunLease(scope.ServiceProvider.GetRequiredService<ImportJobRunner>(), lease, stoppingToken);
                    continue;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception) { ImportWorkerTelemetry.Record("turn", "unavailable"); }
            try { await Task.Delay(options.Value.PollInterval, stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
        }
    }
    private async Task RunLease(ImportJobRunner runner, ImportJobLease lease, CancellationToken stoppingToken)
    {
        using var work = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        using var renewalStop = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var renewal = Renew(lease, work, renewalStop.Token);
        try
        {
            await runner.RunTurnAsync(lease, work.Token);
            ImportWorkerTelemetry.Record("turn", "finished");
        }
        finally
        {
            await renewalStop.CancelAsync();
            await renewal;
        }
    }
    private async Task Renew(ImportJobLease lease, CancellationTokenSource work, CancellationToken stop)
    {
        try
        {
            while (true)
            {
                await Task.Delay(options.Value.RenewalInterval, stop);
                // A distinct scope keeps renewal outside the row's active MongoLedgerSession.
                using var scope = scopes.CreateScope();
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop);
                deadline.CancelAfter(TimeSpan.FromSeconds(5));
                var renewed = await scope.ServiceProvider.GetRequiredService<IImportJobRepository>().RenewAsync(lease, deadline.Token);
                if (renewed is null) { await work.CancelAsync(); return; }
                lease = renewed;
                ImportWorkerTelemetry.Record("renew", "renewed");
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception)
        {
            ImportWorkerTelemetry.Record("renew", "unavailable");
            await work.CancelAsync();
        }
    }
}
