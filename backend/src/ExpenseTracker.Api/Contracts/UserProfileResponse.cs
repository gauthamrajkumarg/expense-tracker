using ExpenseTracker.Domain.Profiles;

namespace ExpenseTracker.Api.Contracts;

public sealed record UserProfileResponse(Guid Id, string? DisplayName, string? Email, string? HomeCurrency,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, long Version)
{
    public static UserProfileResponse FromDomain(UserProfile profile) => new(profile.Id, profile.DisplayName,
        profile.Email, profile.HomeCurrency?.Value, profile.CreatedAt, profile.UpdatedAt, profile.Version);
}
