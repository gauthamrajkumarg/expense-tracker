using System.Text.Json;
using System.Threading.RateLimiting;
using ExpenseTracker.Application.Abstractions;
using ExpenseTracker.Application.Transactions;
using ExpenseTracker.Domain.Common;

namespace ExpenseTracker.Api.Endpoints;

public static class TransactionInterpretEndpoints
{
    private const string RateLimitPolicy = "TransactionInterpretation";
    private const int MaximumBodyBytes = 4096;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static IServiceCollection AddTransactionInterpretation(this IServiceCollection services)
    {
        services.AddScoped<ITransactionDraftInterpreter, DeterministicTransactionDraftInterpreter>();
        services.AddRateLimiter(options => options.AddPolicy(RateLimitPolicy, context =>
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

    public static IEndpointRouteBuilder MapTransactionInterpretEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/transactions/interpret", Interpret)
            .RequireAuthorization("AuthenticatedUser").RequireRateLimiting(RateLimitPolicy)
            .WithName("InterpretTransaction").Accepts<InterpretTransactionRequest>("application/json")
            .Produces<TransactionDraft>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status415UnsupportedMediaType).ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
        return endpoints;
    }

    private static async Task<IResult> Interpret(HttpContext context, ICurrentUser currentUser,
        ITransactionDraftInterpreter interpreter, CancellationToken cancellationToken)
    {
        // Parse inside this boundary: framework binding/exception diagnostics can contain
        // sensitive JSON tokens. Neither parser nor service exception objects are logged.
        context.Response.Headers.CacheControl = "no-store";
        try
        {
            if (!context.Request.HasJsonContentType()) return Results.Problem(statusCode: 415, title: "Use an application/json body.");
            if (context.Request.ContentLength > MaximumBodyBytes) return InvalidText();
            var buffer = new byte[MaximumBodyBytes + 1]; var count = 0;
            while (count < buffer.Length)
            {
                var read = await context.Request.Body.ReadAsync(buffer.AsMemory(count), cancellationToken);
                if (read == 0) break;
                count += read;
            }
            if (count > MaximumBodyBytes) return InvalidText();
            var request = JsonSerializer.Deserialize<InterpretTransactionRequest>(buffer.AsSpan(0, count), JsonOptions);
            if (string.IsNullOrWhiteSpace(request?.Text) || request.Text.Length > DeterministicTransactionDraftInterpreter.MaximumTextLength)
                return InvalidText();
            var draft = await interpreter.InterpretAsync(currentUser.RequireIdentity(), request, cancellationToken);
            return Results.Ok(draft);
        }
        catch (JsonException) { return InvalidText(); }
        catch (DomainValidationException error) { return Results.ValidationProblem(new Dictionary<string, string[]> { [error.Field] = [error.Message] }); }
        catch (BadHttpRequestException) { return InvalidText(); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return Results.StatusCode(499);
        }
        catch (Exception)
        {
            // Never include exception messages/details or financial input in logs/errors.
            return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Quick Entry is temporarily unavailable. Your text has not been saved.");
        }
    }

    private static IResult InvalidText() => Results.ValidationProblem(new Dictionary<string, string[]>
    {
        ["text"] = ["Use a JSON text field containing between 1 and 500 characters."]
    });
}
