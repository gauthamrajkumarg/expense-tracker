using System.Collections.Immutable;
using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Transactions;
using ExpenseTracker.Domain.Imports;

namespace ExpenseTracker.Application.Imports;

public enum ImportDraftState { Uploaded, Prepared, Confirmed, Expired }
public enum ImportJobState { Pending, Running, Completed, Failed }
public enum ImportRowOutcome { Pending, Accepted, Duplicate, Rejected }
public enum ImportDuplicateDecision { Unreviewed, Keep, Skip }

public sealed record ImportHardIdentityMatch(string FinancialFingerprint, Guid TransactionId);
public sealed record ImportIdentityReview(string Code, Guid TransactionId);
public sealed record ImportSourceView(Guid Id, Guid AccountId, string Label, long Version);
public sealed record ImportMappingProfileView(Guid Id, Guid SourceId, Guid AccountId, string Label, ImportMapping Mapping, long Version);
public sealed record ImportColumnView(int Index, string Header, string Label);
public sealed record ImportDraftView(Guid Id, Guid SourceId, Guid AccountId, ImportDraftState State, long Version,
    DateTimeOffset ExpiresAt, int RowCount, int IssueCount, ImmutableArray<ImportColumnView> Columns = default);
public sealed record ImportCandidateBaseline(long FingerprintRevision, ImmutableArray<Guid> CandidateTransactionIds);
public sealed record ImportPreviewRow(int RowNumber, ImportOriginalFields Original, ImportFinancialData? Proposal,
    ImmutableArray<ImportRowIssue> Issues, bool CorrectionApplied, bool Excluded,
    ImportDuplicateDecision DuplicateDecision, ImportCandidateBaseline CandidateBaseline, ImportIdentityReview? IdentityReview = null, Guid? CategoryId = null, string? Note = null);
public sealed record ImportRowPage(Guid DraftId, long Version, ImmutableArray<ImportPreviewRow> Rows, string? Continuation);
public sealed record ImportPreparedRow(int RowNumber, Guid OperationId, string SourceIdentityKey, string FinancialFingerprint,
    ImportCandidateBaseline CandidateBaseline, CreateTransactionCommand Command, ImportOriginalFields Original,
    bool CorrectionApplied, bool Excluded, ImportDuplicateDecision DuplicateDecision);
public sealed record FrozenImportDraft(Guid Id, Guid SourceId, Guid AccountId, long Version,
    ImmutableArray<ImportPreparedRow> Rows, string ConfirmationFingerprint);
public sealed record ImportJobView(Guid Id, Guid DraftId, Guid SourceId, Guid AccountId, ImportJobState State, long Version,
    int Total, int Pending, int Accepted, int Duplicate, int Rejected, int CorrectedAccepted,
    bool PartialSuccess, bool Retryable, DateTimeOffset? ExpiresAt);
public sealed record ImportRowCommitResult(int RowNumber, ImportRowOutcome Outcome, bool CorrectionApplied,
    string? ReasonCode, Guid? TransactionId);
public sealed record ImportResultPage(Guid JobId, long Version, ImmutableArray<ImportRowCommitResult> Rows, string? Continuation);
public sealed record ImportJobLease(Guid JobId, UserIdentity Owner, Guid FencingToken, DateTimeOffset ExpiresAt);
