using ExpenseTracker.Application.Abstractions;

namespace ExpenseTracker.Application.Identity;

public sealed class GlobalLogoutCoordinator(IIdentitySessionRevoker identitySessions, IWebSessionRevoker webSessions)
{
    public async Task RevokeAllAsync(UserIdentity identity, CancellationToken cancellationToken)
    {
        await RevokeAsync(() => identitySessions.RevokeAllAsync(identity, cancellationToken), "keycloak", cancellationToken);
        await RevokeAsync(() => webSessions.RevokeAllAsync(identity, cancellationToken), "redis", cancellationToken);
    }

    private static async Task RevokeAsync(Func<Task> revoke, string category, CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            await revoke();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Even cancellation exceptions can retain private dependency messages/inner errors.
            throw new OperationCanceledException("Session revocation was cancelled.", cancellationToken);
        }
        catch (Exception)
        {
            // Dependency exception messages can contain credentials or session content.
            throw new GlobalLogoutException(category);
        }
    }
}

public sealed class GlobalLogoutException(string category) : Exception("Session revocation is temporarily unavailable.")
{
    public string Category { get; } = category;
}
