using System.Globalization;
using System.Text.Json.Serialization;
using ExpenseTracker.Application.Transactions;
using ExpenseTracker.Domain.Transactions;

namespace ExpenseTracker.Api.Contracts;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateTransactionRequest([property: JsonRequired] Guid OperationId, Guid AccountId, Guid CategoryId, string TransactionType, string Amount,
    DateOnly OccurredOn, string? Note = null, string? Currency = null, string? Merchant = null);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateTransactionRequest(Guid AccountId, Guid CategoryId, string TransactionType, string Amount,
    DateOnly OccurredOn, long Version, string? Note = null, string? Currency = null, string? Merchant = null);
public sealed record TransactionResponse(Guid Id, Guid AccountId, Guid CategoryId, string TransactionType, string Amount,
    string Currency, DateOnly OccurredOn, string? Note, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, long Version, string? Merchant)
{
    public static TransactionResponse FromDomain(FinancialTransaction transaction) =>
        new(transaction.Id, transaction.AccountId, transaction.CategoryId, transaction.TransactionType,
            transaction.Amount.Value.ToString(CultureInfo.InvariantCulture), transaction.Currency.Value, transaction.OccurredOn,
            transaction.Note, transaction.CreatedAt, transaction.UpdatedAt, transaction.Version, transaction.Merchant);
}
public sealed record TransactionPageResponse(TransactionResponse[] Items, string? NextCursor)
{
    public static TransactionPageResponse FromPage(TransactionPage page) => new(page.Items.Select(TransactionResponse.FromDomain).ToArray(), page.NextCursor);
}
