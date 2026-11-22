using System.Text.Json.Serialization;
using ExpenseTracker.Application.Organization;
using ExpenseTracker.Domain.Organization;

namespace ExpenseTracker.Api.Contracts;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CategorizationRuleDraftRequest(string Name, string MatchField, string MatchText,
    string TransactionType, Guid CategoryId, int Priority)
{
    public CategorizationRuleDraft ToCommand() => new(Name, MatchField, MatchText, TransactionType, CategoryId, Priority);
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateCategorizationRuleRequest(string Name, string MatchField, string MatchText,
    string TransactionType, Guid CategoryId, int Priority, long Version)
{
    public CategorizationRuleDraft ToCommand() => new(Name, MatchField, MatchText, TransactionType, CategoryId, Priority);
}

public sealed record CategorizationRuleResponse(Guid Id, string Name, string MatchField, string MatchText,
    string TransactionType, Guid CategoryId, int Priority, bool IsEnabled, DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt, long Version)
{
    public static CategorizationRuleResponse FromDomain(CategorizationRule rule) => new(rule.Id, rule.Name,
        rule.MatchField, rule.MatchText, rule.TransactionType, rule.CategoryId, rule.Priority, rule.IsEnabled,
        rule.CreatedAt, rule.UpdatedAt, rule.Version);
}

public sealed record CategorizationPreviewItemResponse(Guid TransactionId, DateOnly OccurredOn, string? Merchant,
    string? Description, Guid CurrentCategoryId, long Version, string CategoryAssignmentSource);
public sealed record CategorizationPreviewResponse(CategorizationRuleResponse Rule, int TotalMatches,
    IReadOnlyList<CategorizationPreviewItemResponse> Sample, int WinningMatches,
    int ShadowedMatches, int ProtectedMatches)
{
    public static CategorizationPreviewResponse FromApplication(CategorizationPreview preview) => new(
        CategorizationRuleResponse.FromDomain(preview.Rule), preview.TotalMatches,
        preview.Sample.Select(x => new CategorizationPreviewItemResponse(x.TransactionId, x.OccurredOn, x.Merchant,
            x.Description, x.CurrentCategoryId, x.Version, x.CategoryAssignmentSource)).ToArray(),
        preview.WinningMatches, preview.ShadowedMatches, preview.ProtectedMatches);
}
public sealed record CategorizationApplyResponse(Guid RuleId, int MatchedCount, int AppliedCount,
    int ProtectedCount, int ShadowedCount, int CorrectionCount);
