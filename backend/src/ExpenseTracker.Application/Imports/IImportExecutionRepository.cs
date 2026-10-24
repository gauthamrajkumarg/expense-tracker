using ExpenseTracker.Application.Identity;

namespace ExpenseTracker.Application.Imports;

public sealed record ImportExecutionRow(Guid AccountId, Guid SourceId, ImportPreparedRow Row);
public interface IImportExecutionRepository
{
    Task<ImportRowCommitResult?> ReadResultAsync(UserIdentity owner, Guid jobId, int rowNumber, CancellationToken ct);
    Task<Guid> ReadOperationIdAsync(UserIdentity owner, Guid jobId, int rowNumber, CancellationToken ct);
    Task<ImportExecutionRow> FenceAndReadAsync(ImportJobLease lease, int rowNumber, CancellationToken ct);
    Task<ImportHardIdentityMatch?> ReadClaimAsync(UserIdentity owner, ImportExecutionRow row, CancellationToken ct);
    Task<bool> GuardReviewAsync(ImportJobLease lease, ImportExecutionRow row, CancellationToken ct);
    Task AcceptClaimAsync(ImportJobLease lease, ImportExecutionRow row, Guid transactionId, CancellationToken ct);
    Task CompleteAsync(ImportJobLease lease, ImportRowCommitResult result, CancellationToken ct);
    // An independent primary/majority read, only after the outer coordinator has disposed its session.
    Task<ImportRowCommitResult?> ReconcileAsync(UserIdentity owner, Guid jobId, int rowNumber, CancellationToken ct);
}
