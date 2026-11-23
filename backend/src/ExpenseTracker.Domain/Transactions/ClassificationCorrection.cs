using ExpenseTracker.Domain.Common;

namespace ExpenseTracker.Domain.Transactions;

public sealed record ClassificationCorrection(
    Guid Id,
    Guid PreviousCategoryId,
    Guid NewCategoryId,
    bool PreviousIsTaxDeductible,
    bool NewIsTaxDeductible,
    bool PreviousIsReimbursable,
    bool NewIsReimbursable,
    string PreviousAssignmentSource,
    string NewAssignmentSource,
    Guid? PreviousAppliedRuleId,
    Guid? NewAppliedRuleId,
    string ReasonCode,
    string? Note,
    DateTimeOffset CreatedAt,
    long PreviousVersion,
    long NewVersion,
    Guid? ReversesCorrectionId = null)
{
    public static ClassificationCorrection Create(FinancialTransaction previous, Guid newCategoryId,
        bool isTaxDeductible, bool isReimbursable, string source, Guid? appliedRuleId,
        string reasonCode, string? note, DateTimeOffset now, Guid? reversesCorrectionId = null)
    {
        if (string.IsNullOrWhiteSpace(reasonCode) || reasonCode.Trim().Length > 64)
            throw new DomainValidationException("reasonCode", "A reason code of at most 64 characters is required.");
        if (note?.Length > 500)
            throw new DomainValidationException("note", "A classification note must contain at most 500 characters.");

        return new(Guid.NewGuid(), previous.CategoryId, newCategoryId,
            previous.IsTaxDeductible, isTaxDeductible,
            previous.IsReimbursable, isReimbursable,
            previous.CategoryAssignmentSource, source,
            previous.AppliedRuleId, appliedRuleId,
            reasonCode.Trim(), string.IsNullOrWhiteSpace(note) ? null : note.Trim(), now,
            previous.Version, checked(previous.Version + 1), reversesCorrectionId);
    }
}
