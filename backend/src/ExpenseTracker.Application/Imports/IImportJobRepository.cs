using ExpenseTracker.Application.Identity;
namespace ExpenseTracker.Application.Imports;

public sealed record ConfirmImportCommand(Guid OperationId, long ExpectedVersion);
public sealed record RetryImportCommand(Guid OperationId, long ExpectedVersion);
public sealed record ImportJobOperation(Guid JobId, string Kind, Guid ResourceId, long ExpectedVersion, string? ConfirmationFingerprint = null);
public interface IImportJobRepository
{
    Task<ImportJobView?> FindAsync(UserIdentity owner, Guid jobId, CancellationToken ct);
    Task<ImportJobView?> FindDraftAsync(UserIdentity owner, Guid draftId, CancellationToken ct);
    Task<ImportJobOperation?> FindOperationAsync(UserIdentity owner, Guid operationId, CancellationToken ct);
    Task EnsureQuotaAsync(UserIdentity owner, bool additionalPayload, CancellationToken ct);
    Task<ImportJobView> CreateAsync(UserIdentity owner, FrozenImportDraft draft, ConfirmImportCommand command, CancellationToken ct);
    Task<ImportJobView> RequeueAsync(UserIdentity owner, ImportJobView job, RetryImportCommand command, CancellationToken ct);
    Task<ImportResultPage> ListResultsAsync(UserIdentity owner, Guid jobId, string? cursor, int limit, CancellationToken ct);
    Task<ImportJobLease?> TryClaimNextAsync(Guid workerId, CancellationToken ct);
    Task<ImportJobLease?> RenewAsync(ImportJobLease lease, CancellationToken ct);
    Task<IReadOnlyList<int>> ReadPendingAsync(ImportJobLease lease, CancellationToken ct);
    Task FinishTurnAsync(ImportJobLease lease, bool failed, CancellationToken ct);
    Task CleanupExpiredAsync(CancellationToken ct);
}
