using ExpenseTracker.Application.Identity;

namespace ExpenseTracker.Application.Imports;

// A top-level worker operation: invoke directly in a fresh dependency scope, never inside
// another ledger coordinator transaction. This method owns the outer commit and only then normalizes.
public interface IImportRowCommitter
{
    Task<ImportRowCommitResult> CommitAsync(ImportJobLease lease, int rowNumber, CancellationToken cancellationToken);
}
