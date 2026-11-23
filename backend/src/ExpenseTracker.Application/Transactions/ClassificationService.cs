using ExpenseTracker.Application.Categories;
using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Ledger;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Transactions;

namespace ExpenseTracker.Application.Transactions;

public sealed class ClassificationService(ITransactionRepository transactions, ICategoryRepository categories,
    ILedgerWriteCoordinator writes, TimeProvider timeProvider)
{
    public Task<FinancialTransaction> UpdateAsync(UserIdentity owner, Guid transactionId,
        UpdateClassificationCommand command, CancellationToken cancellationToken) => writes.ExecuteAsync(async ct =>
    {
        var current = await Find(owner, transactionId, ct);
        ResourceName.RequireVersion(command.Version, current.Version);
        if (current.CategoryId == command.CategoryId && current.IsTaxDeductible == command.IsTaxDeductible &&
            current.IsReimbursable == command.IsReimbursable)
            throw new DomainValidationException("classification", "The classification must change.");
        var category = await categories.FindAsync(owner, command.CategoryId, ct) ?? throw new LedgerNotFoundException();
        var updated = current.ApplyClassification(category, command.IsTaxDeductible, command.IsReimbursable,
            TransactionAssignmentSource.Manual, null, "user_correction", command.Note, command.Version,
            timeProvider.GetUtcNow());
        if (!await transactions.TryUpdateAsync(owner, updated, command.Version, true, false, ct)) throw Changed();
        return updated;
    }, cancellationToken);

    public async Task<CorrectionPage> ListCorrectionsAsync(UserIdentity owner, Guid transactionId,
        string? cursor, int limit, CancellationToken cancellationToken)
    {
        if (limit is < 1 or > 50) throw new DomainValidationException("limit", "The page size must be between 1 and 50.");
        var transaction = await Find(owner, transactionId, cancellationToken);
        var after = cursor is null ? null : CorrectionCursor.Decode(cursor);
        var ordered = transaction.Corrections.OrderByDescending(x => x.NewVersion)
            .ThenByDescending(x => x.Id.ToString("D"), StringComparer.Ordinal);
        if (after is not null) ordered = ordered.Where(after.IsAfter).OrderByDescending(x => x.NewVersion)
            .ThenByDescending(x => x.Id.ToString("D"), StringComparer.Ordinal);
        var rows = ordered.Take(limit + 1).ToArray();
        var items = rows.Take(limit).ToArray();
        var next = rows.Length > limit ? new CorrectionCursor(items[^1].NewVersion, items[^1].Id).Encode() : null;
        return new(items, next);
    }

    public Task<FinancialTransaction> ReverseAsync(UserIdentity owner, Guid transactionId, Guid correctionId,
        long expectedVersion, string? note, CancellationToken cancellationToken) => writes.ExecuteAsync(async ct =>
    {
        var current = await Find(owner, transactionId, ct);
        ResourceName.RequireVersion(expectedVersion, current.Version);
        var reversedIds = current.Corrections.Where(x => x.ReversesCorrectionId.HasValue)
            .Select(x => x.ReversesCorrectionId!.Value).ToHashSet();
        var latest = current.Corrections.LastOrDefault(x => !x.ReversesCorrectionId.HasValue && !reversedIds.Contains(x.Id));
        if (latest is null || latest.Id != correctionId)
            throw new LedgerConflictException("Only the latest unreversed correction can be reversed.");
        var category = await categories.FindAsync(owner, latest.PreviousCategoryId, ct) ?? throw new LedgerNotFoundException();
        var updated = current.ApplyClassification(category, latest.PreviousIsTaxDeductible,
            latest.PreviousIsReimbursable, TransactionAssignmentSource.Manual, null, "correction_reversed", note,
            expectedVersion, timeProvider.GetUtcNow(), latest.Id);
        if (!await transactions.TryUpdateAsync(owner, updated, expectedVersion, true, false, ct)) throw Changed();
        return updated;
    }, cancellationToken);

    private async Task<FinancialTransaction> Find(UserIdentity owner, Guid id, CancellationToken ct) =>
        await transactions.FindAsync(owner, id, ct) ?? throw new LedgerNotFoundException();

    private static LedgerConflictException Changed() => new("The transaction changed. Reload and retry.");
}
