namespace ExpenseTracker.Application.Profiles;

public sealed record UpdateUserProfileCommand(string DisplayName, string HomeCurrency, long Version);
