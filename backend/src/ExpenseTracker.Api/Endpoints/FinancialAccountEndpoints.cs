using ExpenseTracker.Api.Contracts;
using ExpenseTracker.Application.Abstractions;
using ExpenseTracker.Application.Accounts;

namespace ExpenseTracker.Api.Endpoints;

public static class FinancialAccountEndpoints
{
    public static IEndpointRouteBuilder MapFinancialAccountEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var accounts = endpoints.MapGroup("/api/accounts").RequireAuthorization("AuthenticatedUser");
        accounts.MapGet("", (ICurrentUser currentUser, FinancialAccountService service, CancellationToken cancellationToken,
            bool includeArchived = false) => LedgerEndpointResults.ExecuteAsync(async () =>
                Results.Ok((await service.ListAsync(currentUser.RequireIdentity(), includeArchived, cancellationToken))
                    .Select(FinancialAccountResponse.FromDomain).ToArray())))
            .WithLedgerContract<FinancialAccountResponse[]>("ListFinancialAccounts");
        accounts.MapGet("/{accountId:guid}", (Guid accountId, ICurrentUser currentUser, FinancialAccountService service,
            CancellationToken cancellationToken) => LedgerEndpointResults.ExecuteAsync(async () =>
                Results.Ok(FinancialAccountResponse.FromDomain(await service.GetAsync(currentUser.RequireIdentity(), accountId, cancellationToken)))))
            .WithLedgerContract<FinancialAccountResponse>("GetFinancialAccount");
        accounts.MapPost("", (CreateFinancialAccountRequest request, ICurrentUser currentUser, FinancialAccountService service,
            CancellationToken cancellationToken) => LedgerEndpointResults.ExecuteAsync(async () =>
            {
                var account = await service.CreateAsync(currentUser.RequireIdentity(),
                    new(request.Name, request.Type, request.Currency, request.OpeningBalance), cancellationToken);
                return Results.Created($"/api/accounts/{account.Id:D}", FinancialAccountResponse.FromDomain(account));
            }))
            .WithLedgerContract<FinancialAccountResponse>("CreateFinancialAccount", StatusCodes.Status201Created);
        accounts.MapPatch("/{accountId:guid}", (Guid accountId, UpdateFinancialAccountRequest request, ICurrentUser currentUser,
            FinancialAccountService service, CancellationToken cancellationToken) => LedgerEndpointResults.ExecuteAsync(async () =>
                Results.Ok(FinancialAccountResponse.FromDomain(await service.UpdateAsync(currentUser.RequireIdentity(), accountId,
                    new(request.Name, request.Version), cancellationToken)))))
            .WithLedgerContract<FinancialAccountResponse>("UpdateFinancialAccount");
        accounts.MapDelete("/{accountId:guid}", (Guid accountId, long version, ICurrentUser currentUser, FinancialAccountService service,
            CancellationToken cancellationToken) => LedgerEndpointResults.ExecuteAsync(async () =>
                Results.Ok(FinancialAccountResponse.FromDomain(await service.ArchiveAsync(currentUser.RequireIdentity(), accountId, version, cancellationToken)))))
            .WithLedgerContract<FinancialAccountResponse>("ArchiveFinancialAccount");
        return endpoints;
    }
}
