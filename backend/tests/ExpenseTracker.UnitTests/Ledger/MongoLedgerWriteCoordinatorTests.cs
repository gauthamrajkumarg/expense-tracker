using ExpenseTracker.Infrastructure.Persistence.Ledger;
using MongoDB.Driver;
using Xunit;

namespace ExpenseTracker.UnitTests.Ledger;

public sealed class MongoLedgerWriteCoordinatorTests
{
    [Fact]
    public void Transient_transaction_error_is_safe_to_report_as_retryable_conflict()
    {
        var error = new MongoException("transient");
        error.AddErrorLabel("TransientTransactionError");

        Assert.True(MongoLedgerWriteCoordinator.IsRetryableConflict(error));
    }

    [Fact]
    public void Unknown_commit_result_is_not_safe_to_report_as_retryable_conflict()
    {
        var error = new MongoException("unknown");
        error.AddErrorLabel("UnknownTransactionCommitResult");

        Assert.False(MongoLedgerWriteCoordinator.IsRetryableConflict(error));
    }
}
