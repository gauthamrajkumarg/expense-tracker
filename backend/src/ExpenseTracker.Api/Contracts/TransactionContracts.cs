using System.Globalization;
using System.Text.Json.Serialization;
using ExpenseTracker.Application.Transactions;
using ExpenseTracker.Domain.Transactions;

namespace ExpenseTracker.Api.Contracts;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateTransactionRequest([property: JsonRequired] Guid OperationId, Guid AccountId, Guid CategoryId, string TransactionType, string Amount,
    DateOnly OccurredOn, string? Note = null, string? Currency = null, string? Merchant = null);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateTransactionRequest(Guid AccountId, Guid CategoryId, string TransactionType, string Amount,
    DateOnly OccurredOn, long Version, string? Note = null, string? Currency = null, string? Merchant = null);
public sealed record TransactionResponse(Guid Id, Guid AccountId, Guid CategoryId, string TransactionType, string Amount,
    string Currency, DateOnly OccurredOn, string? Note, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, long Version, string? Merchant,
    TransactionNormalizationResponse? Normalization, bool IsTaxDeductible, bool IsReimbursable,
    string CategoryAssignmentSource, Guid? AppliedRuleId, int CorrectionCount)
{
    public static TransactionResponse FromDomain(FinancialTransaction transaction, TransactionNormalizationView? normalization = null) =>
        new(transaction.Id, transaction.AccountId, transaction.CategoryId, transaction.TransactionType,
            transaction.Amount.Value.ToString(CultureInfo.InvariantCulture), transaction.Currency.Value, transaction.OccurredOn,
            transaction.Note, transaction.CreatedAt, transaction.UpdatedAt, transaction.Version, transaction.Merchant,
            normalization is not null && normalization.Snapshot.TransactionVersion == transaction.Version
                ? TransactionNormalizationResponse.FromView(normalization) : null,
            transaction.IsTaxDeductible, transaction.IsReimbursable, transaction.CategoryAssignmentSource,
            transaction.AppliedRuleId, transaction.Corrections.Count);
}
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateClassificationRequest(Guid CategoryId, bool IsTaxDeductible,
    bool IsReimbursable, long Version, string? Note = null)
{
    public UpdateClassificationCommand ToCommand() => new(CategoryId, IsTaxDeductible, IsReimbursable, Version, Note);
}
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ReverseClassificationCorrectionRequest(long Version, string? Note = null);
public sealed record ClassificationCorrectionResponse(Guid Id, Guid PreviousCategoryId, Guid NewCategoryId,
    bool PreviousIsTaxDeductible, bool NewIsTaxDeductible, bool PreviousIsReimbursable, bool NewIsReimbursable,
    string PreviousAssignmentSource, string NewAssignmentSource, Guid? PreviousAppliedRuleId, Guid? NewAppliedRuleId,
    string ReasonCode, string? Note, DateTimeOffset CreatedAt, long PreviousVersion, long NewVersion,
    Guid? ReversesCorrectionId)
{
    public static ClassificationCorrectionResponse FromDomain(ClassificationCorrection value) => new(value.Id,
        value.PreviousCategoryId, value.NewCategoryId, value.PreviousIsTaxDeductible, value.NewIsTaxDeductible,
        value.PreviousIsReimbursable, value.NewIsReimbursable, value.PreviousAssignmentSource,
        value.NewAssignmentSource, value.PreviousAppliedRuleId, value.NewAppliedRuleId, value.ReasonCode, value.Note,
        value.CreatedAt, value.PreviousVersion, value.NewVersion, value.ReversesCorrectionId);
}
public sealed record ClassificationCorrectionPageResponse(IReadOnlyList<ClassificationCorrectionResponse> Items,
    string? NextCursor)
{
    public static ClassificationCorrectionPageResponse FromApplication(CorrectionPage page) =>
        new(page.Items.Select(ClassificationCorrectionResponse.FromDomain).ToArray(), page.NextCursor);
}
public sealed record TransactionNormalizationResponse(Guid Id, Guid OperationId, long TransactionVersion, string OriginalAmount,
    string SourceCurrency, string? NormalizedAmount, string TargetCurrency, string? Rate, string Provider, string DataSetVersion,
    DateOnly EffectiveDate, DateTimeOffset? EffectiveAt, DateTimeOffset RetrievedAt, DateTimeOffset CreatedAt,
    string RoundingRule, int Scale, string Status, string? Reason, string? Derivation, bool BasisChanged, bool TransactionVersionCurrent)
{
    public static TransactionNormalizationResponse FromView(TransactionNormalizationView view)
    {
        var snapshot = view.Snapshot;
        return new(snapshot.Id, snapshot.OperationId, snapshot.TransactionVersion, snapshot.OriginalAmount, snapshot.SourceCurrency,
            snapshot.NormalizedAmount, snapshot.TargetCurrency, snapshot.Rate, snapshot.Provider, snapshot.DataSetVersion,
            snapshot.EffectiveDate, snapshot.EffectiveAt, snapshot.RetrievedAt, snapshot.CreatedAt, snapshot.RoundingRule,
            snapshot.Scale, snapshot.Status, snapshot.Reason, snapshot.Derivation, view.BasisChanged, view.TransactionVersionCurrent);
    }
}
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RecalculateTransactionNormalizationsRequest([property: JsonRequired] Guid OperationId, string? Cursor = null, int Limit = 50);
public sealed record RecalculateTransactionNormalizationsResponse(int Available, int SameCurrency, int Stale, int Unavailable,
    int Failed, string? NextCursor, string TargetCurrency)
{
    public static RecalculateTransactionNormalizationsResponse FromPage(RecalculationPage page) =>
        new(page.Available, page.SameCurrency, page.Stale, page.Unavailable, page.Failed, page.ContinuationCursor, page.TargetCurrency);
}
public sealed record TransactionPageResponse(TransactionResponse[] Items, string? NextCursor)
{
    public static TransactionPageResponse FromPage(TransactionPage page) => new(page.Items.Select(item => TransactionResponse.FromDomain(item)).ToArray(), page.NextCursor);
}
