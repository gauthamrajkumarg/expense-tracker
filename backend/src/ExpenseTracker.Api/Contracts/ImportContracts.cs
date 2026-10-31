using System.Text.Json.Serialization;
using System.Globalization;
using ExpenseTracker.Application.Imports;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Imports;

namespace ExpenseTracker.Api.Contracts;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ImportSourceRequest(Guid Id, Guid AccountId, string Label, long Version = 0);
public sealed record ImportSourceResponse(Guid Id, Guid AccountId, string Label, long Version)
{
    public static ImportSourceResponse From(ImportSourceView x) => new(x.Id, x.AccountId, x.Label, x.Version);
}
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ImportMappingContract(int DateColumn, string DateFormat, string NumberConvention, string AmountMode,
    int? AmountColumn = null, int? DebitColumn = null, int? CreditColumn = null, int? CurrencyColumn = null,
    int? MerchantColumn = null, int? CategoryColumn = null, int? ExternalIdColumn = null, int? NoteColumn = null)
{
    public ImportMapping ToMapping() => new(DateColumn, DateFormat,
        NumberConvention switch { "invariantDecimal" => ImportNumberConvention.InvariantDecimal, "enUsGrouping" => ImportNumberConvention.EnUsGrouping, "enGbGrouping" => ImportNumberConvention.EnGbGrouping, "deDeGrouping" => ImportNumberConvention.DeDeGrouping, _ => throw Invalid() },
        AmountMode switch { "signedPositiveIncome" => ImportAmountMode.SignedPositiveIncome, "signedPositiveExpense" => ImportAmountMode.SignedPositiveExpense, "debitCredit" => ImportAmountMode.DebitCredit, _ => throw Invalid() },
        AmountColumn, DebitColumn, CreditColumn, CurrencyColumn, MerchantColumn, CategoryColumn, ExternalIdColumn, NoteColumn);
    public static ImportMappingContract From(ImportMapping x) => new(x.DateColumn, x.DateFormat,
        x.NumberConvention switch { ImportNumberConvention.InvariantDecimal => "invariantDecimal", ImportNumberConvention.EnUsGrouping => "enUsGrouping", ImportNumberConvention.EnGbGrouping => "enGbGrouping", _ => "deDeGrouping" },
        x.AmountMode switch { ImportAmountMode.SignedPositiveIncome => "signedPositiveIncome", ImportAmountMode.SignedPositiveExpense => "signedPositiveExpense", _ => "debitCredit" },
        x.AmountColumn, x.DebitColumn, x.CreditColumn, x.CurrencyColumn, x.MerchantColumn, x.CategoryColumn, x.ExternalIdColumn, x.NoteColumn);
    private static DomainValidationException Invalid() => new("mapping", "The import input is invalid.");
}
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ImportProfileRequest(Guid Id, Guid SourceId, string Label, ImportMappingContract Mapping, long Version = 0);
public sealed record ImportProfileResponse(Guid Id, Guid SourceId, Guid AccountId, string Label, ImportMappingContract Mapping, long Version)
{
    public static ImportProfileResponse From(ImportMappingProfileView x) => new(x.Id, x.SourceId, x.AccountId, x.Label, ImportMappingContract.From(x.Mapping), x.Version);
}
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ImportUploadRequest(Guid OperationId, Guid SourceId, Guid AccountId, string DisplayFilename, string Base64);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ImportPreviewRequest(long Version, ImportMappingContract Mapping, Guid IncomeCategoryId, Guid ExpenseCategoryId,
    Guid? ProfileId = null, long? ProfileVersion = null, bool AcknowledgeDefaultCategory = false);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ImportOperationRequest(Guid OperationId, long Version);
public sealed record ImportColumnResponse(int Index, string Header, string Label);
public sealed record ImportDraftResponse(Guid Id, Guid SourceId, Guid AccountId, string State, long Version, DateTimeOffset ExpiresAt, int RowCount, int IssueCount, ImportColumnResponse[] Columns)
{
    public static ImportDraftResponse From(ImportDraftView x) => new(x.Id, x.SourceId, x.AccountId, x.State.ToString().ToLowerInvariant(), x.Version, x.ExpiresAt, x.RowCount, x.IssueCount, x.Columns.IsDefault ? [] : x.Columns.Select(c => new ImportColumnResponse(c.Index, c.Header, c.Label)).ToArray());
}
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ImportFinancialContract(DateOnly OccurredOn, string TransactionType, string Amount, string Currency, string? Merchant)
{
    public ImportFinancialData ToFinancial()
    {
        if (Amount is null || !decimal.TryParse(Amount, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount) || amount <= 0 ||
            Canonical(Amount) != amount.ToString("0.############################", CultureInfo.InvariantCulture) ||
            !System.Text.RegularExpressions.Regex.IsMatch(Amount, "^[0-9]+(?:\\.[0-9]+)?$", System.Text.RegularExpressions.RegexOptions.CultureInvariant))
            throw new DomainValidationException("financial", "The import input is invalid.");
        return new(OccurredOn, TransactionType, amount, Currency, Merchant);
    }
    private static string Canonical(string value)
    {
        var parts = value.Split('.', 2); var whole = parts[0].TrimStart('0');
        var fraction = parts.Length == 2 ? parts[1].TrimEnd('0') : "";
        return (whole.Length == 0 ? "0" : whole) + (fraction.Length == 0 ? "" : "." + fraction);
    }
    public static ImportFinancialContract From(ImportFinancialData x) => new(x.OccurredOn, x.TransactionType, x.Amount.ToString("0.############################", CultureInfo.InvariantCulture), x.Currency, x.Merchant);
}
public sealed record ImportOriginalContract(string Date, string? Amount, string? Debit, string? Credit, string? Currency, string? Merchant, string? Category, string? ExternalId, string? Note)
{
    public static ImportOriginalContract From(ImportOriginalFields x) => new(x.Date, x.Amount, x.Debit, x.Credit, x.Currency, x.Merchant, x.Category, x.ExternalId, x.Note);
}
public sealed record ImportIssueContract(string Code, string Field);
public sealed record ImportIdentityReviewContract(string Code, Guid TransactionId);
public sealed record ImportPreviewRowResponse(int RowNumber, ImportOriginalContract Original, ImportFinancialContract? Proposal,
    ImportIssueContract[] Issues, bool CorrectionApplied, bool Excluded, string DuplicateDecision, long FingerprintRevision,
    Guid[] CandidateTransactionIds, ImportIdentityReviewContract? IdentityReview, Guid? CategoryId, string? Note)
{
    public static ImportPreviewRowResponse From(ImportPreviewRow x) => new(x.RowNumber, ImportOriginalContract.From(x.Original), x.Proposal is null ? null : ImportFinancialContract.From(x.Proposal),
        x.Issues.Select(i => new ImportIssueContract(i.Code, i.Field)).ToArray(), x.CorrectionApplied, x.Excluded, x.DuplicateDecision.ToString().ToLowerInvariant(),
        x.CandidateBaseline.FingerprintRevision, x.CandidateBaseline.CandidateTransactionIds.ToArray(), x.IdentityReview is null ? null : new(x.IdentityReview.Code, x.IdentityReview.TransactionId), x.CategoryId, x.Note);
}
public sealed record ImportRowsResponse(Guid DraftId, long Version, ImportPreviewRowResponse[] Rows, string? Continuation)
{
    public static ImportRowsResponse From(ImportRowPage x) => new(x.DraftId, x.Version, x.Rows.Select(ImportPreviewRowResponse.From).ToArray(), x.Continuation);
}
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ImportCorrectionContract(int RowNumber, ImportFinancialContract? Financial = null, Guid? CategoryId = null,
    string? Note = null, bool Excluded = false, string DuplicateDecision = "unreviewed")
{
    public ImportRowCorrection ToCorrection() => new(RowNumber, Financial?.ToFinancial(), CategoryId, Note, Excluded,
        DuplicateDecision switch { "unreviewed" => ImportDuplicateDecision.Unreviewed, "keep" => ImportDuplicateDecision.Keep, "skip" => ImportDuplicateDecision.Skip, _ => throw new DomainValidationException("rows", "The import input is invalid.") });
}
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ImportCorrectionsRequest(long Version, ImportCorrectionContract[] Rows);
public sealed record ImportJobResponse(Guid Id, Guid DraftId, Guid SourceId, Guid AccountId, string State, long Version,
    int Total, int Pending, int Accepted, int Duplicate, int Rejected, int CorrectedAccepted, bool PartialSuccess, bool Retryable, DateTimeOffset? ExpiresAt)
{
    public static ImportJobResponse From(ImportJobView x) => new(x.Id, x.DraftId, x.SourceId, x.AccountId, x.State.ToString().ToLowerInvariant(), x.Version,
        x.Total, x.Pending, x.Accepted, x.Duplicate, x.Rejected, x.CorrectedAccepted, x.PartialSuccess, x.Retryable, x.ExpiresAt);
}
public sealed record ImportResultRowResponse(int RowNumber, string Outcome, bool CorrectionApplied, string? ReasonCode, Guid? TransactionId);
public sealed record ImportResultsResponse(Guid JobId, long Version, ImportResultRowResponse[] Rows, string? Continuation)
{
    public static ImportResultsResponse From(ImportResultPage x) => new(x.JobId, x.Version, x.Rows.Select(r => new ImportResultRowResponse(r.RowNumber, r.Outcome.ToString().ToLowerInvariant(), r.CorrectionApplied, r.ReasonCode, r.TransactionId)).ToArray(), x.Continuation);
}
