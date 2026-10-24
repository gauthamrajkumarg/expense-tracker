namespace ExpenseTracker.Application.Imports;

public sealed class ImportJobRunner(IImportJobRepository repository, IImportRowCommitter committer)
{
    public async Task RunTurnAsync(ImportJobLease lease, CancellationToken ct)
    {
        foreach (var row in (await repository.ReadPendingAsync(lease, ct)).Take(50))
        {
            var committed = false;
            for (var attempt = 1; attempt <= 3; attempt++)
            {
                ct.ThrowIfCancellationRequested();
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
                deadline.CancelAfter(TimeSpan.FromSeconds(10));
                try
                {
                    // The committer owns its outer transaction and subsequent normalization.
                    await committer.CommitAsync(lease, row, deadline.Token);
                    committed = true;
                    break;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception)
                {
                    if (attempt < 3) await Task.Delay(TimeSpan.FromMilliseconds(100 * attempt), ct);
                }
            }
            if (!committed)
            {
                await repository.FinishTurnAsync(lease, true, ct);
                return;
            }
        }
        await repository.FinishTurnAsync(lease, false, ct);
    }
}
