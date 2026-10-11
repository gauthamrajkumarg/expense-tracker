using System.Text.Json.Serialization;

namespace ExpenseTracker.Api.Contracts;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateUserProfileRequest(string DisplayName, string HomeCurrency, long Version);
