using System.Globalization;
using System.Text.Json.Serialization;
using ExpenseTracker.Domain.Accounts;

namespace ExpenseTracker.Api.Contracts;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateFinancialAccountRequest(string Name, string Type, string Currency, string OpeningBalance);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateFinancialAccountRequest(string Name, long Version);

public sealed record FinancialAccountResponse(Guid Id, string Name, string Type, string Currency, string OpeningBalance,
    string Status, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, long Version)
{
    public static FinancialAccountResponse FromDomain(FinancialAccount account) =>
        new(account.Id, account.Name, account.Type, account.Currency.Value, account.OpeningBalance.Value.ToString(CultureInfo.InvariantCulture),
            account.Status, account.CreatedAt, account.UpdatedAt, account.Version);
}
