using ExpenseTracker.Api.Authentication;
using ExpenseTracker.Api.Contracts;
using ExpenseTracker.Application.Abstractions;
using ExpenseTracker.Application.Recurring;

namespace ExpenseTracker.Api.Endpoints;

public static class RecurringEndpoints
{
    public static IEndpointRouteBuilder MapRecurringEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/recurring-candidates").RequireAuthorization("AuthenticatedUser");
        group.MapGet("", (bool? includeDismissed, ICurrentUser user, RecurringService service, CancellationToken ct) =>
            LedgerEndpointResults.ExecuteAsync(async () => Results.Ok(RecurringOverviewResponse.FromApplication(
                await service.ListAsync(user.RequireIdentity(), includeDismissed ?? false, ct)))))
            .WithLedgerContract<RecurringOverviewResponse>("ListRecurringCandidates")
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);
        group.MapPut("/{fingerprint}/decision", (string fingerprint, PutRecurringDecisionRequest request,
            ICurrentUser user, RecurringService service, CancellationToken ct) =>
            LedgerEndpointResults.ExecuteAsync(async () => Results.Ok(RecurringDecisionResponse.FromDomain(
                await service.PutDecisionAsync(user.RequireIdentity(), fingerprint, request.ToCommand(), ct)))))
            .WithLedgerContract<RecurringDecisionResponse>("PutRecurringDecision")
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);
        group.MapDelete("/{fingerprint}/decision", (string fingerprint, long version, ICurrentUser user,
            RecurringService service, CancellationToken ct) => LedgerEndpointResults.ExecuteAsync(async () =>
                Results.Ok(RecurringDecisionResponse.FromDomain(
                    await service.ResetDecisionAsync(user.RequireIdentity(), fingerprint, version, ct)))))
            .WithLedgerContract<RecurringDecisionResponse>("ResetRecurringDecision");
        return endpoints;
    }
}
