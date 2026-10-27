using ExpenseTracker.Domain.Organization;

namespace ExpenseTracker.Application.Organization;

public sealed record CategorizationRuleDraft(string Name, string MatchField, string MatchText,
    string TransactionType, Guid CategoryId, int Priority);

public sealed record CategorizationPreviewItem(Guid TransactionId, DateOnly OccurredOn, string? Merchant,
    string? Description, Guid CurrentCategoryId, long Version, string CategoryAssignmentSource);

public sealed record CategorizationPreview(CategorizationRule Rule, int TotalMatches,
    IReadOnlyList<CategorizationPreviewItem> Sample);

public sealed record CategorizationApplyResult(Guid RuleId, int MatchedCount, int AppliedCount);
