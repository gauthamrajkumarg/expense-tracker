using ExpenseTracker.Application.Identity;

namespace ExpenseTracker.Application.Abstractions;

public interface IIdentitySessionRevoker
{
    Task RevokeAllAsync(UserIdentity identity, CancellationToken cancellationToken);
}
