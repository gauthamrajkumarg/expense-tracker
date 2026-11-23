using ExpenseTracker.Application.Ledger;
using ExpenseTracker.Application.Recurring;
using ExpenseTracker.Domain.Common;

namespace ExpenseTracker.Api.Endpoints;

internal static class LedgerEndpointResults
{
    internal static async Task<IResult> ExecuteAsync(Func<Task<IResult>> action)
    {
        try { return await action(); }
        catch (DomainValidationException error)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { [error.Field] = [error.Message] });
        }
        catch (LedgerNotFoundException)
        {
            return Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Resource not found.");
        }
        catch (LedgerConflictException error)
        {
            return Results.Problem(statusCode: StatusCodes.Status409Conflict, title: "The resource could not be changed.", detail: error.Message);
        }
        catch (RecurringCapacityExceededException error)
        {
            return Results.Problem(statusCode: StatusCodes.Status422UnprocessableEntity,
                title: "Recurring analysis capacity exceeded.", detail: error.Message);
        }
    }

    internal static RouteHandlerBuilder WithLedgerContract<T>(this RouteHandlerBuilder endpoint, string name, int success = StatusCodes.Status200OK) =>
        endpoint.WithName(name).Produces<T>(success).ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized).ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
}
