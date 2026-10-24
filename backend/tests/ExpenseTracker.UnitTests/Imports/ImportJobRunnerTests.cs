using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Imports;
using Xunit;

namespace ExpenseTracker.UnitTests.Imports;

public sealed class ImportJobRunnerTests
{
    private static readonly ImportJobLease Lease = new(Guid.NewGuid(), new("issuer", "owner"), Guid.NewGuid(), DateTimeOffset.UtcNow.AddMinutes(1));
    [Fact]
    public async Task Three_transient_failures_preserve_remaining_rows_and_mark_same_job_failed()
    {
        var jobs = new Repository(2); var committer = new Committer { Failures = 3 };
        await new ImportJobRunner(jobs, committer).RunTurnAsync(Lease, default);
        Assert.Equal(new[] { 1, 1, 1 }, committer.Attempts); Assert.Empty(committer.Accepted); Assert.Equal(true, jobs.Failed);
    }
    [Fact]
    public async Task Transient_failures_retry_same_row_then_continue_to_later_rows()
    {
        var jobs = new Repository(2); var committer = new Committer { Failures = 2 };
        await new ImportJobRunner(jobs, committer).RunTurnAsync(Lease, default);
        Assert.Equal(new[] { 1, 1, 1, 2 }, committer.Attempts); Assert.Equal(new[] { 1, 2 }, committer.Accepted); Assert.Equal(false, jobs.Failed);
    }
    [Fact]
    public async Task Turn_is_bounded_to_fifty_rows_even_if_port_returns_more()
    {
        var jobs = new Repository(60); var committer = new Committer();
        await new ImportJobRunner(jobs, committer).RunTurnAsync(Lease, default);
        Assert.Equal(50, committer.Accepted.Count); Assert.Equal(50, committer.Accepted[^1]);
    }
    [Fact]
    public async Task Graceful_shutdown_leaves_lease_and_unfinished_rows_for_recovery()
    {
        var jobs = new Repository(2); using var shutdown = new CancellationTokenSource();
        var committer = new Committer { Shutdown = shutdown };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ImportJobRunner(jobs, committer).RunTurnAsync(Lease, shutdown.Token));
        Assert.Null(jobs.Failed); Assert.Empty(committer.Accepted); Assert.Single(committer.Attempts);
    }
    private sealed class Committer : IImportRowCommitter
    {
        public int Failures { get; set; }
        public CancellationTokenSource? Shutdown { get; init; }
        public List<int> Attempts { get; } = [];
        public List<int> Accepted { get; } = [];
        public Task<ImportRowCommitResult> CommitAsync(ImportJobLease lease, int row, CancellationToken ct)
        {
            Attempts.Add(row); Shutdown?.Cancel(); ct.ThrowIfCancellationRequested();
            if (Failures-- > 0) throw new IOException("synthetic failure");
            Accepted.Add(row); return Task.FromResult(new ImportRowCommitResult(row, ImportRowOutcome.Accepted, false, null, Guid.NewGuid()));
        }
    }
    private sealed class Repository(int count) : IImportJobRepository
    {
        public bool? Failed { get; private set; }
        public Task<IReadOnlyList<int>> ReadPendingAsync(ImportJobLease lease, CancellationToken ct) => Task.FromResult<IReadOnlyList<int>>(Enumerable.Range(1, count).ToArray());
        public Task FinishTurnAsync(ImportJobLease lease, bool failed, CancellationToken ct) { Failed = failed; return Task.CompletedTask; }
        public Task<ImportJobView?> FindAsync(UserIdentity owner, Guid id, CancellationToken ct) => throw new NotSupportedException();
        public Task<ImportJobView?> FindDraftAsync(UserIdentity owner, Guid id, CancellationToken ct) => throw new NotSupportedException();
        public Task<ImportJobOperation?> FindOperationAsync(UserIdentity owner, Guid id, CancellationToken ct) => throw new NotSupportedException();
        public Task EnsureQuotaAsync(UserIdentity owner, bool additional, CancellationToken ct) => throw new NotSupportedException();
        public Task<ImportJobView> CreateAsync(UserIdentity owner, FrozenImportDraft draft, ConfirmImportCommand command, CancellationToken ct) => throw new NotSupportedException();
        public Task<ImportJobView> RequeueAsync(UserIdentity owner, ImportJobView job, RetryImportCommand command, CancellationToken ct) => throw new NotSupportedException();
        public Task<ImportResultPage> ListResultsAsync(UserIdentity owner, Guid job, string? cursor, int limit, CancellationToken ct) => throw new NotSupportedException();
        public Task<ImportJobLease?> TryClaimNextAsync(Guid worker, CancellationToken ct) => throw new NotSupportedException();
        public Task<ImportJobLease?> RenewAsync(ImportJobLease lease, CancellationToken ct) => throw new NotSupportedException();
        public Task CleanupExpiredAsync(CancellationToken ct) => throw new NotSupportedException();
    }
}
