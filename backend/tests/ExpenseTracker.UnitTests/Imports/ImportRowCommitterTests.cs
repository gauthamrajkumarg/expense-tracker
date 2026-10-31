using System.Collections.Immutable;
using ExpenseTracker.Application.Accounts;
using ExpenseTracker.Application.Categories;
using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Imports;
using ExpenseTracker.Application.Ledger;
using ExpenseTracker.Application.Transactions;
using ExpenseTracker.Testing;
using Xunit;

namespace ExpenseTracker.UnitTests.Imports;

[CollectionDefinition("Import commit normalization", DisableParallelization = true)]
public sealed class ImportCommitNormalizationCollection;

[Collection("Import commit normalization")]
public sealed class ImportRowCommitterTests
{
    private static readonly UserIdentity Owner = new("issuer", "owner");
    [Fact]
    public async Task Normalization_context_outage_after_commit_preserves_acceptance()
    {
        var f = await Fixture.Create(); f.Execution.FailOperationRead = true;
        Assert.Equal(ImportRowOutcome.Accepted, (await f.Committer.CommitAsync(f.Lease, 1, default)).Outcome);
        Assert.NotNull(await f.Transactions.FindCreateReceiptAsync(Owner, f.Execution.Row.Row.OperationId, default));
    }
    [Fact]
    public async Task Unknown_outer_commit_reconciles_after_disposal_then_normalizes_committed_receipt()
    {
        var f = await Fixture.Create(); f.Writes.UnknownCommit = true;
        Assert.Equal(ImportRowOutcome.Accepted, (await f.Committer.CommitAsync(f.Lease, 1, default)).Outcome);
        Assert.True(f.Execution.ReconciledOutside); Assert.True(f.Normalization.SawCommitted);
    }
    [Fact]
    public async Task Infrastructure_failure_before_result_is_retryable_not_permanent_rejection()
    {
        var f = await Fixture.Create(); f.Execution.FailRead = true;
        await Assert.ThrowsAsync<InjectedFailure>(() => f.Committer.CommitAsync(f.Lease, 1, default)); Assert.Null(f.Execution.Result);
    }
    [Fact]
    public async Task Exclusion_and_explicit_skip_do_not_execute_invalid_commands()
    {
        foreach (var excluded in new[] { false, true })
        {
            var f = await Fixture.Create(); var row = f.Execution.Row.Row;
            f.Execution.Row = f.Execution.Row with { Row = row with { Excluded = excluded, DuplicateDecision = ImportDuplicateDecision.Skip, Command = row.Command with { Amount = "invalid" } } };
            var result = await f.Committer.CommitAsync(f.Lease, 1, default);
            Assert.Equal(ImportRowOutcome.Rejected, result.Outcome); Assert.Equal(excluded ? "excluded" : "skipped", result.ReasonCode);
            Assert.Null(await f.Transactions.FindCreateReceiptAsync(Owner, row.OperationId, default));
        }
    }
    private sealed class InjectedFailure : Exception;
    private sealed class Coordinator : ILedgerWriteCoordinator
    {
        public bool Active { get; private set; }
        public bool UnknownCommit { get; set; }
        public async Task<T> ExecuteAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken ct)
        {
            T value; Active = true; try { value = await operation(ct); } finally { Active = false; }
            if (UnknownCommit) throw new InjectedFailure(); return value;
        }
    }
    private sealed class Execution(Coordinator coordinator, ImportExecutionRow row) : IImportExecutionRepository
    {
        public ImportExecutionRow Row { get; set; } = row;
        public ImportRowCommitResult? Result { get; set; }
        public bool FailOperationRead { get; set; }
        public bool FailRead { get; set; }
        public bool ReconciledOutside { get; private set; }
        public Task<ImportRowCommitResult?> ReadResultAsync(UserIdentity owner, Guid job, int number, CancellationToken ct) => Task.FromResult(Result);
        public Task<Guid> ReadOperationIdAsync(UserIdentity owner, Guid job, int number, CancellationToken ct) => FailOperationRead ? throw new InjectedFailure() : Task.FromResult(Row.Row.OperationId);
        public Task<ImportExecutionRow> FenceAndReadAsync(ImportJobLease lease, int number, CancellationToken ct) => FailRead ? throw new InjectedFailure() : Task.FromResult(Row);
        public Task<ImportHardIdentityMatch?> ReadClaimAsync(UserIdentity owner, ImportExecutionRow value, CancellationToken ct) => Task.FromResult<ImportHardIdentityMatch?>(null);
        public Task<bool> GuardReviewAsync(ImportJobLease lease, ImportExecutionRow value, CancellationToken ct) => Task.FromResult(true);
        public Task AcceptClaimAsync(ImportJobLease lease, ImportExecutionRow value, Guid id, CancellationToken ct) => Task.CompletedTask;
        public Task CompleteAsync(ImportJobLease lease, ImportRowCommitResult result, CancellationToken ct) { Result = result; return Task.CompletedTask; }
        public Task<ImportRowCommitResult?> ReconcileAsync(UserIdentity owner, Guid job, int number, CancellationToken ct)
        { ReconciledOutside = !coordinator.Active; if (coordinator.Active) throw new InvalidOperationException(); return Task.FromResult(Result); }
    }
    private sealed class Normalization(Coordinator coordinator, Execution execution, InMemoryTransactionRepository transactions) : ITransactionNormalizationAccess
    {
        public bool SawCommitted { get; private set; }
        public async Task<TransactionNormalizationSnapshot?> NormalizeVersionAsync(UserIdentity owner, Guid id, long version, Guid operation, CancellationToken ct)
        {
            SawCommitted = !coordinator.Active && execution.Result?.TransactionId == id && await transactions.FindCreateReceiptAsync(owner, operation, ct) is not null;
            throw new InjectedFailure();
        }
        public Task<TransactionNormalizationSnapshot> NormalizeAsync(UserIdentity owner, Guid id, Guid operation, CancellationToken ct) => throw new NotSupportedException();
        public Task<TransactionNormalizationView?> GetCurrentAsync(UserIdentity owner, Guid id, CancellationToken ct) => throw new NotSupportedException();
    }
    private sealed record Fixture(ImportRowCommitter Committer, ImportJobLease Lease, Coordinator Writes, Execution Execution, Normalization Normalization, InMemoryTransactionRepository Transactions)
    {
        public static async Task<Fixture> Create()
        {
            var accounts = new InMemoryFinancialAccountRepository(); var categories = new InMemoryCategoryRepository();
            var transactions = new InMemoryTransactionRepository(accounts, categories); var setup = new InMemoryLedgerWriteCoordinator();
            var account = await new FinancialAccountService(accounts, TimeProvider.System, setup).CreateAsync(Owner, new("Wallet", "cash", "THB", "0"), default);
            var category = await new CategoryService(categories, transactions, TimeProvider.System, setup).CreateAsync(Owner, new("Food", "expense"), default);
            var operation = Guid.NewGuid(); var command = new CreateTransactionCommand(operation, account.Id, category.Id, "expense", "12", new(2026, 10, 1));
            var row = new ImportPreparedRow(1, operation, "key", "fingerprint", new(0, ImmutableArray<Guid>.Empty), command, new("2026-10-01", "-12", null, null, null, null, null, null, null), false, false, ImportDuplicateDecision.Keep);
            var writes = new Coordinator(); var execution = new Execution(writes, new(account.Id, Guid.NewGuid(), row)); var normalization = new Normalization(writes, execution, transactions);
            var service = new TransactionService(transactions, accounts, categories, writes, TimeProvider.System, normalization);
            return new(new(execution, new(transactions, accounts, categories, TimeProvider.System), service, writes), new(Guid.NewGuid(), Owner, Guid.NewGuid(), DateTimeOffset.UtcNow.AddMinutes(5)), writes, execution, normalization, transactions);
        }
    }
}
