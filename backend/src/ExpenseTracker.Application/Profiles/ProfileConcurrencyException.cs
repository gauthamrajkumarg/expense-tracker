namespace ExpenseTracker.Application.Profiles;

public sealed class ProfileConcurrencyException() : Exception("The profile changed. Reload it before updating.")
{
}
