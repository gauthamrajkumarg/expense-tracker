using ExpenseTracker.Api.Contracts;
using ExpenseTracker.Application.Abstractions;
using ExpenseTracker.Application.Transactions;
using ExpenseTracker.Domain.Common;
using System.Globalization;

namespace ExpenseTracker.Api.Endpoints;

public static class TransactionEndpoints
{
    public static IEndpointRouteBuilder MapTransactionEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/transactions").RequireAuthorization("AuthenticatedUser");
        group.MapGet("/summary", (ICurrentUser currentUser, LedgerSummaryQueries queries, CancellationToken cancellationToken) =>
            LedgerEndpointResults.ExecuteAsync(async () => Results.Ok(await queries.GetAsync(currentUser.RequireIdentity(), cancellationToken))))
            .WithLedgerContract<LedgerSummary>("GetLedgerSummary");
        group.MapGet("", (ICurrentUser currentUser, TransactionQueries queries, CancellationToken cancellationToken,
            Guid? accountId = null, Guid? categoryId = null, string? transactionType = null, string? currency = null,
            string? from = null, string? to = null, string? cursor = null, int limit = 50, string? query = null) =>
            LedgerEndpointResults.ExecuteAsync(async () => Results.Ok(TransactionPageResponse.FromPage(await queries.ListAsync(
                currentUser.RequireIdentity(), new(accountId, categoryId, transactionType, currency, ParseDate(from, "from"), ParseDate(to, "to"), query),
                cursor is null ? null : TransactionCursor.Decode(cursor), limit, cancellationToken)))))
            .WithLedgerContract<TransactionPageResponse>("ListTransactions");
        group.MapGet("/{transactionId:guid}", (Guid transactionId, ICurrentUser currentUser, TransactionService service,
            CancellationToken cancellationToken) => LedgerEndpointResults.ExecuteAsync(async () => Results.Ok(TransactionResponse.FromDomain(
                await service.GetAsync(currentUser.RequireIdentity(), transactionId, cancellationToken)))))
            .WithLedgerContract<TransactionResponse>("GetTransaction");
        group.MapPost("", (CreateTransactionRequest request, ICurrentUser currentUser, TransactionService service,
            CancellationToken cancellationToken) => LedgerEndpointResults.ExecuteAsync(async () =>
            {
                var transaction = await service.CreateAsync(currentUser.RequireIdentity(), new(request.OperationId, request.AccountId, request.CategoryId,
                    request.TransactionType, request.Amount, request.OccurredOn, request.Note, request.Currency, request.Merchant), cancellationToken);
                return Results.Created($"/api/transactions/{transaction.Id:D}", TransactionResponse.FromDomain(transaction));
            })).WithLedgerContract<TransactionResponse>("CreateTransaction", StatusCodes.Status201Created);
        group.MapPatch("/{transactionId:guid}", (Guid transactionId, UpdateTransactionRequest request, ICurrentUser currentUser,
            TransactionService service, CancellationToken cancellationToken) => LedgerEndpointResults.ExecuteAsync(async () =>
                Results.Ok(TransactionResponse.FromDomain(await service.UpdateAsync(currentUser.RequireIdentity(), transactionId,
                    new(request.AccountId, request.CategoryId, request.TransactionType, request.Amount, request.OccurredOn,
                        request.Version, request.Note, request.Currency, request.Merchant), cancellationToken)))))
            .WithLedgerContract<TransactionResponse>("UpdateTransaction");
        group.MapDelete("/{transactionId:guid}", (Guid transactionId, long version, ICurrentUser currentUser,
            TransactionService service, CancellationToken cancellationToken) => LedgerEndpointResults.ExecuteAsync(async () =>
            {
                await service.DeleteAsync(currentUser.RequireIdentity(), transactionId, version, cancellationToken);
                return Results.NoContent();
            })).WithName("DeleteTransaction").Produces(StatusCodes.Status204NoContent).ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized).ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        return endpoints;
    }

    private static DateOnly? ParseDate(string? value, string field)
    {
        if (value is null) return null;
        if (DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) && date != default) return date;
        throw new DomainValidationException(field, "A calendar date is required.");
    }
}
