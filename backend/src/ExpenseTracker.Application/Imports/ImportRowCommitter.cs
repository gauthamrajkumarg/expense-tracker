using ExpenseTracker.Application.Ledger;
using ExpenseTracker.Application.Transactions;
using ExpenseTracker.Domain.Common;

namespace ExpenseTracker.Application.Imports;

public sealed class ImportRowCommitter(IImportExecutionRepository repository, TransactionCreationCore creation,
    TransactionService transactions, ILedgerWriteCoordinator writes) : IImportRowCommitter
{
    public async Task<ImportRowCommitResult> CommitAsync(ImportJobLease lease, int rowNumber, CancellationToken cancellationToken)
    {
        ImportRowCommitResult result;
        try
        {
            result = await writes.ExecuteAsync(async ct =>
            {
                var prior = await repository.ReadResultAsync(lease.Owner, lease.JobId, rowNumber, ct);
                if (prior is not null) return prior;
                var execution = await repository.FenceAndReadAsync(lease, rowNumber, ct);
                var row = execution.Row;
                ImportRowCommitResult Outcome(ImportRowOutcome outcome, string? reason, Guid? id = null) => new(rowNumber, outcome, row.CorrectionApplied, reason, id);
                ImportRowCommitResult outcome;
                if (row.Excluded) outcome = Outcome(ImportRowOutcome.Rejected, "excluded");
                else
                {
                    var claim = await repository.ReadClaimAsync(lease.Owner, execution, ct);
                    if (claim is not null)
                        outcome = claim.FinancialFingerprint == row.FinancialFingerprint
                            ? Outcome(ImportRowOutcome.Duplicate, "source_duplicate", claim.TransactionId)
                            : Outcome(ImportRowOutcome.Rejected, "source_identity_conflict");
                    else if (!await repository.GuardReviewAsync(lease, execution, ct)) outcome = Outcome(ImportRowOutcome.Rejected, "review_changed");
                    else if (row.DuplicateDecision == ImportDuplicateDecision.Skip) outcome = Outcome(ImportRowOutcome.Rejected, "skipped");
                    else
                    {
                        try
                        {
                            if (row.Command.OperationId != row.OperationId || row.Command.AccountId != execution.AccountId)
                                throw new InvalidOperationException("Invalid import execution state.");
                            var transaction = await creation.CreateAsync(lease.Owner, row.Command, ct);
                            await repository.AcceptClaimAsync(lease, execution, transaction.Id, ct);
                            outcome = Outcome(ImportRowOutcome.Accepted, null, transaction.Id);
                        }
                        catch (DomainValidationException) { outcome = Outcome(ImportRowOutcome.Rejected, "reference_invalid"); }
                        catch (LedgerNotFoundException) { outcome = Outcome(ImportRowOutcome.Rejected, "reference_invalid"); }
                    }
                }
                await repository.CompleteAsync(lease, outcome, ct);
                return outcome;
            }, cancellationToken);
        }
        catch
        {
            var committed = await repository.ReconcileAsync(lease.Owner, lease.JobId, rowNumber, cancellationToken);
            if (committed is null) throw;
            result = committed;
        }
        if (result.Outcome == ImportRowOutcome.Accepted && result.TransactionId is { } id)
        {
            // The immutable receipt contains version one even if the original was edited later.
            // Normalization's own version checks preserve the ordinary create replay behavior.
            try
            {
                var operationId = await repository.ReadOperationIdAsync(lease.Owner, lease.JobId, rowNumber, cancellationToken);
                await transactions.NormalizeBestEffort(lease.Owner, id, 1, operationId, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            { NormalizationBoundaryTelemetry.Record("write", "canceled"); }
            catch (Exception) { NormalizationBoundaryTelemetry.Record("write", "failed"); }
        }
        return result;

    }
}
