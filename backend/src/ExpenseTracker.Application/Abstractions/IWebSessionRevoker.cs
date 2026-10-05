using ExpenseTracker.Application.Identity;

namespace ExpenseTracker.Application.Abstractions;

public interface IWebSessionRevoker
{
    Task RevokeAllAsync(UserIdentity identity, CancellationToken cancellationToken);
}
