using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Ledger;
using ExpenseTracker.Domain.Common;

namespace ExpenseTracker.Application.Imports;

public sealed class ImportJobService(IImportJobRepository repository, IImportPreparationAccess preparation,
    IImportPreparationRepository drafts, ILedgerWriteCoordinator writes)
{
    public Task<ImportJobView> ConfirmAsync(UserIdentity owner, Guid draftId, ConfirmImportCommand command, CancellationToken ct)
    {
        Validate(command.OperationId, command.ExpectedVersion);
        return writes.ExecuteAsync(async token =>
        {
            await drafts.TouchOwnerAsync(owner, token);
            var prior = await repository.FindOperationAsync(owner, command.OperationId, token);
            if (prior is not null)
            {
                RequireReplay(prior, "confirm", draftId, command.ExpectedVersion);
                return await GetAsync(owner, prior.JobId, token);
            }
            if (await repository.FindDraftAsync(owner, draftId, token) is not null) throw Changed();
            await repository.EnsureQuotaAsync(owner, true, token);
            var frozen = await preparation.FreezeAsync(owner, draftId, command.ExpectedVersion, token);
            return await repository.CreateAsync(owner, frozen, command, token);
        }, ct);
    }
    public async Task<ImportJobView> GetAsync(UserIdentity owner, Guid jobId, CancellationToken ct) =>
        await repository.FindAsync(owner, jobId, ct) ?? throw new LedgerNotFoundException();
    public async Task<ImportResultPage> ListResultsAsync(UserIdentity owner, Guid jobId, string? cursor, int limit, CancellationToken ct)
    {
        if (limit < 1 || limit > 100) throw new DomainValidationException("limit", "The page limit must be between 1 and 100.");
        await GetAsync(owner, jobId, ct);
        return await repository.ListResultsAsync(owner, jobId, cursor, limit, ct);
    }
    public Task<ImportJobView> RetryAsync(UserIdentity owner, Guid jobId, RetryImportCommand command, CancellationToken ct)
    {
        Validate(command.OperationId, command.ExpectedVersion);
        return writes.ExecuteAsync(async token =>
        {
            await drafts.TouchOwnerAsync(owner, token);
            var prior = await repository.FindOperationAsync(owner, command.OperationId, token);
            if (prior is not null)
            {
                RequireReplay(prior, "retry", jobId, command.ExpectedVersion);
                return await GetAsync(owner, jobId, token);
            }
            var job = await GetAsync(owner, jobId, token);
            ResourceName.RequireVersion(command.ExpectedVersion, job.Version);
            if (job.State != ImportJobState.Failed || !job.Retryable) throw Changed();
            await repository.EnsureQuotaAsync(owner, false, token);
            return await repository.RequeueAsync(owner, job, command, token);
        }, ct);
    }
    private static void Validate(Guid operation, long version)
    {
        if (operation == Guid.Empty) throw new DomainValidationException("operationId", "An operation ID is required.");
        if (version < 1) throw new DomainValidationException("version", "A positive version is required.");
    }
    private static void RequireReplay(ImportJobOperation prior, string kind, Guid resource, long version)
    {
        if (prior.Kind != kind || prior.ResourceId != resource || prior.ExpectedVersion != version) throw Changed();
    }
    private static LedgerConflictException Changed() => new("The import job changed. Reload and retry.");
}
