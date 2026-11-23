using ExpenseTracker.Domain.Organization;

namespace ExpenseTracker.Application.Organization;

public sealed record CategorizationRuleDraft(string Name, string MatchField, string MatchText,
    string TransactionType, Guid CategoryId, int Priority);

public sealed record CategorizationPreviewItem(Guid TransactionId, DateOnly OccurredOn, string? Merchant,
    string? Description, Guid CurrentCategoryId, long Version, string CategoryAssignmentSource);

public sealed record CategorizationPreview(CategorizationRule Rule, int TotalMatches,
    IReadOnlyList<CategorizationPreviewItem> Sample, int WinningMatches = 0,
    int ShadowedMatches = 0, int ProtectedMatches = 0);

public sealed record CategorizationApplyResult(Guid RuleId, int MatchedCount, int AppliedCount,
    int ProtectedCount = 0, int ShadowedCount = 0, int CorrectionCount = 0);
