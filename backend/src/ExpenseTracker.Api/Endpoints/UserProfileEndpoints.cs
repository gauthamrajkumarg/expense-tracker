using ExpenseTracker.Api.Contracts;
using ExpenseTracker.Application.Abstractions;
using ExpenseTracker.Application.Profiles;
using ExpenseTracker.Domain.Common;

namespace ExpenseTracker.Api.Endpoints;

public static class UserProfileEndpoints
{
    public static IEndpointRouteBuilder MapUserProfileEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var profile = endpoints.MapGroup("/api/profile").RequireAuthorization("AuthenticatedUser");
        profile.MapGet("", async (ICurrentUser currentUser, UserProfileService service, CancellationToken cancellationToken) =>
            TypedResults.Ok(UserProfileResponse.FromDomain(
                await service.GetOrCreateAsync(currentUser.RequireIdentity(), cancellationToken))))
            .WithName("GetUserProfile")
            .Produces<UserProfileResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        profile.MapPut("", async (UpdateUserProfileRequest request, ICurrentUser currentUser,
            UserProfileService service, CancellationToken cancellationToken) =>
        {
            try
            {
                var result = await service.UpdateAsync(currentUser.RequireIdentity(),
                    new UpdateUserProfileCommand(request.DisplayName, request.HomeCurrency, request.Version), cancellationToken);
                return Results.Ok(UserProfileResponse.FromDomain(result));
            }
            catch (DomainValidationException error)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { [error.Field] = [error.Message] });
            }
            catch (ProfileConcurrencyException)
            {
                return Results.Problem(statusCode: StatusCodes.Status409Conflict,
                    title: "The profile changed.", detail: "Reload the profile and retry with its current version.");
            }
        })
            .WithName("UpdateUserProfile")
            .Produces<UserProfileResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status409Conflict);
        return endpoints;
    }
}
