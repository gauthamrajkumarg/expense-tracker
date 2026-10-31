using ExpenseTracker.Api.Authentication;
using ExpenseTracker.Api.Contracts;
using ExpenseTracker.Application.Abstractions;
using ExpenseTracker.Application.Insights;
using ExpenseTracker.Application.Planning;

namespace ExpenseTracker.Api.Endpoints;

public static class InsightEndpoints
{
    public static IEndpointRouteBuilder MapInsightEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var budgets = endpoints.MapGroup("/api/budgets").RequireAuthorization("AuthenticatedUser");
        budgets.MapGet("/{month}", (string month, ICurrentUser user, MonthlyBudgetService service, CancellationToken ct) =>
            LedgerEndpointResults.ExecuteAsync(async () =>
            {
                var value = await service.GetAsync(user.RequireIdentity(), month, ct);
                return value is null ? Results.NotFound() : Results.Ok(MonthlyBudgetResponse.FromDomain(value));
            })).WithLedgerContract<MonthlyBudgetResponse>("GetMonthlyBudget");
        budgets.MapPut("/{month}", (string month, PutMonthlyBudgetRequest request, ICurrentUser user,
            MonthlyBudgetService service, CancellationToken ct) => LedgerEndpointResults.ExecuteAsync(async () =>
                Results.Ok(MonthlyBudgetResponse.FromDomain(await service.PutAsync(user.RequireIdentity(), month,
                    request.Amount, request.Version, ct)))))
            .WithLedgerContract<MonthlyBudgetResponse>("PutMonthlyBudget");
        endpoints.MapGet("/api/insights/monthly", (string month, string? runwayExpense, ICurrentUser user,
            MonthlyInsightService service, CancellationToken ct) => LedgerEndpointResults.ExecuteAsync(async () =>
                Results.Ok(MonthlyInsightResponse.FromApplication(await service.GetAsync(user.RequireIdentity(),
                    YearMonth.Parse(month), runwayExpense, ct)))))
            .RequireAuthorization("AuthenticatedUser").WithLedgerContract<MonthlyInsightResponse>("GetMonthlyInsight");
        return endpoints;
    }
}
