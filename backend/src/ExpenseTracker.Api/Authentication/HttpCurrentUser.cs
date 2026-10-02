using System.Security.Claims;
using ExpenseTracker.Application.Abstractions;
using ExpenseTracker.Application.Identity;

namespace ExpenseTracker.Api.Authentication;

public sealed class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    public UserIdentity RequireIdentity() => GetIdentity(accessor.HttpContext?.User)
        ?? throw new UnauthorizedAccessException("An authenticated issuer and subject are required.");

    internal static UserIdentity? GetIdentity(ClaimsPrincipal? principal)
    {
        if (principal?.Identity?.IsAuthenticated != true)
        {
            return null;
        }

        var issuer = principal.FindFirst("iss")?.Value;
        var subject = principal.FindFirst("sub")?.Value;
        return string.IsNullOrWhiteSpace(issuer) || string.IsNullOrWhiteSpace(subject)
            ? null
            : new UserIdentity(issuer, subject);
    }
}
