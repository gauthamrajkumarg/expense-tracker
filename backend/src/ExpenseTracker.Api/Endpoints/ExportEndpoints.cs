using ExpenseTracker.Api.Authentication;
using ExpenseTracker.Application.Abstractions;
using ExpenseTracker.Application.Exports;

namespace ExpenseTracker.Api.Endpoints;

public static class ExportEndpoints
{
    public static IEndpointRouteBuilder MapExportEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/export", async (ICurrentUser user, UserDataExportService service, CancellationToken ct) =>
        {
            var bytes = await service.CreateAsync(user.RequireIdentity(), ct);
            return Results.File(bytes, "application/zip", $"expense-tracker-export-{DateTime.UtcNow:yyyyMMdd}.zip");
        }).RequireAuthorization("AuthenticatedUser").WithName("ExportOwnerData")
          .Produces(StatusCodes.Status200OK, contentType: "application/zip")
          .ProducesProblem(StatusCodes.Status401Unauthorized);
        return endpoints;
    }
}
