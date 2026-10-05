using ExpenseTracker.Application.Identity;

namespace ExpenseTracker.Application.Abstractions;

public interface ICurrentUser
{
    UserIdentity RequireIdentity();
}
