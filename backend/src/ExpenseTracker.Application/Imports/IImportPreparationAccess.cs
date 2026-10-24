using System.Collections.Immutable;
using ExpenseTracker.Application.Identity;
using ExpenseTracker.Domain.Imports;

namespace ExpenseTracker.Application.Imports;

public sealed record SaveImportSourceCommand(Guid Id, Guid AccountId, string Label, long ExpectedVersion = 0);
public sealed record SaveImportProfileCommand(Guid Id, string Label, ImportMapping Mapping, long ExpectedVersion = 0);
public sealed record UploadStatementCommand(Guid OperationId, Guid SourceId, Guid AccountId, string DisplayFilename, string Base64);
public sealed record PreviewStatementCommand(long ExpectedVersion, ImportMapping Mapping, Guid IncomeCategoryId, Guid ExpenseCategoryId,
    Guid? ProfileId = null, long? ProfileVersion = null, bool AcknowledgeDefaultCategory = false);
public sealed record ImportRowCorrection(int RowNumber, ImportFinancialData? Financial = null, Guid? CategoryId = null,
    string? Note = null, bool Excluded = false, ImportDuplicateDecision DuplicateDecision = ImportDuplicateDecision.Unreviewed);
public sealed record CorrectImportRowsCommand(long ExpectedVersion, IReadOnlyList<ImportRowCorrection> Rows);

public interface IImportPreparationAccess
{
    Task<ImportDraftView> CreateUploadAsync(UserIdentity owner, UploadStatementCommand command, CancellationToken ct);
    Task<ImportDraftView> GetDraftAsync(UserIdentity owner, Guid draftId, CancellationToken ct);
    Task<ImportDraftView> PreviewAsync(UserIdentity owner, Guid draftId, PreviewStatementCommand command, CancellationToken ct);
    Task<ImportRowPage> ListRowsAsync(UserIdentity owner, Guid draftId, string? cursor, int limit, CancellationToken ct);
    Task<ImportDraftView> CorrectAsync(UserIdentity owner, Guid draftId, CorrectImportRowsCommand command, CancellationToken ct);
    Task CancelDraftAsync(UserIdentity owner, Guid draftId, long expectedVersion, CancellationToken ct);
    Task<FrozenImportDraft> FreezeAsync(UserIdentity owner, Guid draftId, long expectedVersion, CancellationToken ct);
}

// Persistence port; implementations join the current ledger write transaction.
public interface IImportPreparationRepository
{
    Task TouchOwnerAsync(UserIdentity owner, CancellationToken ct);
    Task<int> CountUnconfirmedAsync(UserIdentity owner, DateTimeOffset now, CancellationToken ct);
    Task<ImportDraftData?> FindOperationAsync(UserIdentity owner, Guid operationId, CancellationToken ct);
    Task<ImportDraftData?> FindAsync(UserIdentity owner, Guid draftId, CancellationToken ct);
    Task<byte[]?> ReadUploadAsync(UserIdentity owner, Guid draftId, CancellationToken ct);
    Task InsertAsync(UserIdentity owner, ImportDraftData draft, byte[] bytes, CancellationToken ct);
    Task ReplaceAsync(UserIdentity owner, ImportDraftData draft, long expectedVersion, bool removeUpload, CancellationToken ct);
    Task<IReadOnlyList<ImportStoredRow>> ReadRowsAsync(UserIdentity owner, Guid draftId, CancellationToken ct);
    Task ReplaceRowsAsync(UserIdentity owner, ImportDraftData draft, IReadOnlyList<ImportStoredRow> rows, CancellationToken ct);
    Task CleanupExpiredAsync(DateTimeOffset now, CancellationToken ct);
}
public sealed record ImportDraftData(ImportDraftView View, Guid OperationId, string RequestFingerprint, string StatementDigest,
    PreviewStatementCommand? Mapping = null, bool Canceled = false, string? ConfirmationFingerprint = null);
public sealed record ImportStoredRow(ImportPreviewRow Preview, Guid? CategoryId, string? Note, Guid OperationId,
    string SourceIdentityKey, string? FinancialFingerprint, ImportPreparedRow? Prepared = null);
