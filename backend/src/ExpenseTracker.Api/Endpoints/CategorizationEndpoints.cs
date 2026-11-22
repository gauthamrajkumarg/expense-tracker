using ExpenseTracker.Api.Authentication;
using ExpenseTracker.Api.Contracts;
using ExpenseTracker.Application.Abstractions;
using ExpenseTracker.Application.Organization;

namespace ExpenseTracker.Api.Endpoints;

public static class CategorizationEndpoints
{
    public static IEndpointRouteBuilder MapCategorizationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var rules = endpoints.MapGroup("/api/categorization-rules").RequireAuthorization("AuthenticatedUser");
        rules.MapGet("", (ICurrentUser user, CategorizationService service, CancellationToken ct) =>
            LedgerEndpointResults.ExecuteAsync(async () => Results.Ok((await service.ListAsync(user.RequireIdentity(), ct))
                .Select(CategorizationRuleResponse.FromDomain).ToArray())))
            .WithLedgerContract<CategorizationRuleResponse[]>("ListCategorizationRules");
        rules.MapPost("", (CategorizationRuleDraftRequest request, ICurrentUser user, CategorizationService service,
            CancellationToken ct) => LedgerEndpointResults.ExecuteAsync(async () =>
            {
                var rule = await service.CreateAsync(user.RequireIdentity(), request.ToCommand(), ct);
                return Results.Created($"/api/categorization-rules/{rule.Id:D}", CategorizationRuleResponse.FromDomain(rule));
            })).WithLedgerContract<CategorizationRuleResponse>("CreateCategorizationRule", StatusCodes.Status201Created);
        rules.MapPost("/preview", (CategorizationRuleDraftRequest request, ICurrentUser user, CategorizationService service,
            CancellationToken ct) => LedgerEndpointResults.ExecuteAsync(async () => Results.Ok(
                CategorizationPreviewResponse.FromApplication(await service.PreviewAsync(user.RequireIdentity(), request.ToCommand(), ct)))))
            .WithLedgerContract<CategorizationPreviewResponse>("PreviewCategorizationRule");
        rules.MapPost("/{ruleId:guid}/apply", (Guid ruleId, ICurrentUser user, CategorizationService service,
            CancellationToken ct) => LedgerEndpointResults.ExecuteAsync(async () =>
            {
                var result = await service.ApplyAsync(user.RequireIdentity(), ruleId, ct);
                return Results.Ok(new CategorizationApplyResponse(result.RuleId, result.MatchedCount, result.AppliedCount,
                    result.ProtectedCount, result.ShadowedCount, result.CorrectionCount));
            })).WithLedgerContract<CategorizationApplyResponse>("ApplyCategorizationRule");
        rules.MapPatch("/{ruleId:guid}", (Guid ruleId, UpdateCategorizationRuleRequest request,
            ICurrentUser user, CategorizationService service, CancellationToken ct) =>
            LedgerEndpointResults.ExecuteAsync(async () => Results.Ok(CategorizationRuleResponse.FromDomain(
                await service.UpdateAsync(user.RequireIdentity(), ruleId, request.ToCommand(), request.Version, ct)))))
            .WithLedgerContract<CategorizationRuleResponse>("UpdateCategorizationRule");
        rules.MapDelete("/{ruleId:guid}", (Guid ruleId, long version, ICurrentUser user,
            CategorizationService service, CancellationToken ct) => LedgerEndpointResults.ExecuteAsync(async () =>
                Results.Ok(CategorizationRuleResponse.FromDomain(
                    await service.DisableAsync(user.RequireIdentity(), ruleId, version, ct)))))
            .WithLedgerContract<CategorizationRuleResponse>("DisableCategorizationRule");
        return endpoints;
    }
}
