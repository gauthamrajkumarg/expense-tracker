using ExpenseTracker.Api.Contracts;
using ExpenseTracker.Application.Abstractions;
using ExpenseTracker.Application.Transactions;
using ExpenseTracker.Domain.Common;
using System.Globalization;
using System.Threading.RateLimiting;

namespace ExpenseTracker.Api.Endpoints;

public static class TransactionEndpoints
{
    public static IServiceCollection AddTransactionNormalizationRateLimiting(this IServiceCollection services)
    {
        services.AddRateLimiter(options => options.AddPolicy("TransactionNormalization", context =>
            RateLimitPartition.GetSlidingWindowLimiter(context.RequestServices.GetRequiredService<ICurrentUser>().RequireIdentity(),
                _ => new SlidingWindowRateLimiterOptions
                {
                    PermitLimit = 20,
                    Window = TimeSpan.FromMinutes(1),
                    SegmentsPerWindow = 60,
                    QueueLimit = 0,
                    AutoReplenishment = true
                })));
        return services;
    }
    public static IEndpointRouteBuilder MapTransactionEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/transactions").RequireAuthorization("AuthenticatedUser");
        group.MapGet("/summary", (ICurrentUser currentUser, LedgerSummaryQueries queries, CancellationToken cancellationToken) =>
            LedgerEndpointResults.ExecuteAsync(async () => Results.Ok(await queries.GetAsync(currentUser.RequireIdentity(), cancellationToken))))
            .WithLedgerContract<LedgerSummary>("GetLedgerSummary");
        group.MapGet("", (ICurrentUser currentUser, TransactionQueries queries, CancellationToken cancellationToken,
            Guid? accountId = null, Guid? categoryId = null, string? transactionType = null, string? currency = null,
            string? from = null, string? to = null, string? cursor = null, int limit = 50, string? query = null) =>
            LedgerEndpointResults.ExecuteAsync(async () =>
            {
                var owner = currentUser.RequireIdentity();
                var page = await queries.ListAsync(owner, new(accountId, categoryId, transactionType, currency, ParseDate(from, "from"), ParseDate(to, "to"), query),
                    cursor is null ? null : TransactionCursor.Decode(cursor), limit, cancellationToken);
                var items = new TransactionResponse[page.Items.Count];
                // GET enrichment uses independent reads, without a ledger write session.
                // Bound concurrent database work and retain the repository's page order.
                await Parallel.ForEachAsync(Enumerable.Range(0, items.Length),
                    new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = cancellationToken },
                    async (index, token) => items[index] = await Response(owner, page.Items[index], queries, token));
                return Results.Ok(new TransactionPageResponse(items, page.NextCursor));
            }))
            .WithLedgerContract<TransactionPageResponse>("ListTransactions");
        group.MapGet("/{transactionId:guid}", (Guid transactionId, ICurrentUser currentUser, TransactionService service,
            TransactionQueries queries, CancellationToken cancellationToken) => LedgerEndpointResults.ExecuteAsync(async () =>
            {
                var owner = currentUser.RequireIdentity();
                return Results.Ok(await Response(owner, await service.GetAsync(owner, transactionId, cancellationToken), queries, cancellationToken));
            }))
            .WithLedgerContract<TransactionResponse>("GetTransaction");
        group.MapPost("", (CreateTransactionRequest request, ICurrentUser currentUser, TransactionService service,
            CancellationToken cancellationToken) => LedgerEndpointResults.ExecuteAsync(async () =>
            {
                var owner = currentUser.RequireIdentity();
                var transaction = await service.CreateAsync(owner, new(request.OperationId, request.AccountId, request.CategoryId,
                    request.TransactionType, request.Amount, request.OccurredOn, request.Note, request.Currency, request.Merchant), cancellationToken);
                // The create receipt can be replayed after an edit or home-currency change.
                // Keep its HTTP representation stable; current normalization is available on reads.
                return Results.Created($"/api/transactions/{transaction.Id:D}", TransactionResponse.FromDomain(transaction));
            })).WithLedgerContract<TransactionResponse>("CreateTransaction", StatusCodes.Status201Created);
        group.MapPatch("/{transactionId:guid}", (Guid transactionId, UpdateTransactionRequest request, ICurrentUser currentUser,
            TransactionService service, TransactionQueries queries, CancellationToken cancellationToken) => LedgerEndpointResults.ExecuteAsync(async () =>
            {
                var owner = currentUser.RequireIdentity();
                var transaction = await service.UpdateAsync(owner, transactionId,
                    new(request.AccountId, request.CategoryId, request.TransactionType, request.Amount, request.OccurredOn,
                        request.Version, request.Note, request.Currency, request.Merchant), cancellationToken);
                return Results.Ok(await Response(owner, transaction, queries, cancellationToken));
            }))
            .WithLedgerContract<TransactionResponse>("UpdateTransaction");
        group.MapPatch("/{transactionId:guid}/classification", (Guid transactionId,
            UpdateClassificationRequest request, ICurrentUser currentUser, ClassificationService service,
            TransactionQueries queries, CancellationToken cancellationToken) => LedgerEndpointResults.ExecuteAsync(async () =>
            {
                var owner = currentUser.RequireIdentity();
                var transaction = await service.UpdateAsync(owner, transactionId, request.ToCommand(), cancellationToken);
                return Results.Ok(await Response(owner, transaction, queries, cancellationToken));
            }))
            .WithLedgerContract<TransactionResponse>("UpdateTransactionClassification");
        group.MapGet("/{transactionId:guid}/corrections", (Guid transactionId, ICurrentUser currentUser,
            ClassificationService service, CancellationToken cancellationToken, string? cursor = null, int limit = 50) =>
            LedgerEndpointResults.ExecuteAsync(async () => Results.Ok(ClassificationCorrectionPageResponse.FromApplication(
                await service.ListCorrectionsAsync(currentUser.RequireIdentity(), transactionId, cursor, limit,
                    cancellationToken)))))
            .WithLedgerContract<ClassificationCorrectionPageResponse>("ListTransactionClassificationCorrections");
        group.MapPost("/{transactionId:guid}/corrections/{correctionId:guid}/reverse", (Guid transactionId,
            Guid correctionId, ReverseClassificationCorrectionRequest request, ICurrentUser currentUser,
            ClassificationService service, TransactionQueries queries, CancellationToken cancellationToken) =>
            LedgerEndpointResults.ExecuteAsync(async () =>
            {
                var owner = currentUser.RequireIdentity();
                var transaction = await service.ReverseAsync(owner, transactionId, correctionId, request.Version,
                    request.Note, cancellationToken);
                return Results.Ok(await Response(owner, transaction, queries, cancellationToken));
            }))
            .WithLedgerContract<TransactionResponse>("ReverseTransactionClassificationCorrection");
        group.MapPost("/normalizations/recalculate", (RecalculateTransactionNormalizationsRequest request,
            ICurrentUser currentUser, TransactionNormalizationService normalization, CancellationToken cancellationToken) =>
            LedgerEndpointResults.ExecuteAsync(async () => Results.Ok(RecalculateTransactionNormalizationsResponse.FromPage(
                await normalization.RecalculatePageAsync(currentUser.RequireIdentity(), request.OperationId, request.Cursor,
                    request.Limit, cancellationToken)))))
            .RequireRateLimiting("TransactionNormalization")
            .WithLedgerContract<RecalculateTransactionNormalizationsResponse>("RecalculateTransactionNormalizations")
            .ProducesProblem(StatusCodes.Status429TooManyRequests);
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

    private static async Task<TransactionResponse> Response(ExpenseTracker.Application.Identity.UserIdentity owner,
        ExpenseTracker.Domain.Transactions.FinancialTransaction transaction, TransactionQueries queries,
        CancellationToken cancellationToken)
    {
        return TransactionResponse.FromDomain(transaction, await queries.GetNormalizationAsync(owner, transaction, cancellationToken));
    }
}
