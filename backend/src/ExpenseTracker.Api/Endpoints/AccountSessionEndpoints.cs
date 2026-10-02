using System.Globalization;
using System.Threading.RateLimiting;
using ExpenseTracker.Application.Abstractions;
using ExpenseTracker.Application.Identity;

namespace ExpenseTracker.Api.Endpoints;

public static class AccountSessionEndpoints
{
    private const string RateLimitPolicy = "GlobalLogout";

    public static IServiceCollection AddAccountSessionRateLimiting(this IServiceCollection services)
    {
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = (context, _) =>
            {
                var seconds = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter)
                    ? Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds)) : 60;
                context.HttpContext.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
                return ValueTask.CompletedTask;
            };
            options.AddPolicy(RateLimitPolicy, context =>
            {
                var identity = context.RequestServices.GetRequiredService<ICurrentUser>().RequireIdentity();
                return RateLimitPartition.GetSlidingWindowLimiter(identity, _ => new SlidingWindowRateLimiterOptions
                {
                    PermitLimit = 5,
                    Window = TimeSpan.FromMinutes(1),
                    SegmentsPerWindow = 60,
                    QueueLimit = 0,
                    AutoReplenishment = true
                });
            });
        });
        return services;
    }

    public static IEndpointRouteBuilder MapAccountSessionEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/account/sessions/revoke-all", async (
            ICurrentUser currentUser, GlobalLogoutCoordinator coordinator, HttpContext context,
            ILogger<GlobalLogoutCoordinator> logger, CancellationToken cancellationToken) =>
        {
            try
            {
                await coordinator.RevokeAllAsync(currentUser.RequireIdentity(), cancellationToken);
                return Results.NoContent();
            }
            catch (GlobalLogoutException error)
            {
                logger.LogWarning("Global logout failed. CorrelationId: {CorrelationId}; Category: {Category}", context.TraceIdentifier, error.Category);
                context.Response.Headers.RetryAfter = "5";
                return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                    title: "Session revocation is temporarily unavailable.", detail: "Retry this request to complete session revocation.");
            }
        })
            .WithName("RevokeAllAccountSessions")
            .RequireAuthorization("AuthenticatedUser")
            .RequireRateLimiting(RateLimitPolicy)
            .Produces(StatusCodes.Status204NoContent)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
        return endpoints;
    }
}
