using Microsoft.Extensions.Options;
using System.Collections.Concurrent;
using System.Threading.RateLimiting;
using ExpenseTracker.Application.Abstractions;
using ExpenseTracker.Application.Identity;
using ExpenseTracker.Domain.Imports;

namespace ExpenseTracker.Api.Endpoints;

public sealed class ImportRequestGate
{
    private readonly SemaphoreSlim parsing;
    public ImportRequestGate(IOptions<ImportBoundaryLimits> options)
    {
        parsing = new(options.Value.ParsingConcurrency, options.Value.ParsingConcurrency);
    }
    private readonly ConcurrentDictionary<UserIdentity, byte> active = new();
    public bool TryEnter(UserIdentity owner)
    {
        if (!active.TryAdd(owner, 0)) return false;
        if (parsing.Wait(0)) return true;
        active.TryRemove(owner, out _); return false;
    }
    public void Exit(UserIdentity owner) { active.TryRemove(owner, out _); parsing.Release(); }
}
public static class ImportRequestBoundary
{
    public static IServiceCollection AddImportHttp(this IServiceCollection services)
    {
        services.AddOptions<ImportBoundaryLimits>().Validate(limits =>
            limits.UploadBytes is > 0 and <= ImportLimits.MaxRequestBytes &&
            limits.CorrectionBytes is > 0 and <= ImportLimits.MaxCorrectionRequestBytes &&
            limits.ParsingConcurrency is > 0 and <= 4 && limits.CallsPerMinute == 5,
            "Import HTTP limits are invalid.").ValidateOnStart();
        services.AddSingleton<ImportRequestGate>();
        services.AddRateLimiter(options => options.AddPolicy("ImportParse", context =>
            RateLimitPartition.GetSlidingWindowLimiter(context.RequestServices.GetRequiredService<ICurrentUser>().RequireIdentity(), _ => new SlidingWindowRateLimiterOptions
            { PermitLimit = context.RequestServices.GetRequiredService<IOptions<ImportBoundaryLimits>>().Value.CallsPerMinute, Window = TimeSpan.FromMinutes(1), SegmentsPerWindow = 60, QueueLimit = 0, AutoReplenishment = true })));
        return services;
    }
    public static IApplicationBuilder UseImportHttp(this IApplicationBuilder app) => app.Use(async (context, next) =>
    {
        if (!context.Request.Path.StartsWithSegments("/api/imports")) { await next(context); return; }
        var request = context.Request;
        var parse = request.Method == "POST" && (request.Path == "/api/imports/uploads" || request.Path.Value!.EndsWith("/preview", StringComparison.Ordinal));
        var gate = context.RequestServices.GetRequiredService<ImportRequestGate>();
        UserIdentity? owner = null;
        if (parse)
        {
            owner = context.RequestServices.GetRequiredService<ICurrentUser>().RequireIdentity();
            if (!gate.TryEnter(owner))
            {
                context.Response.Headers.RetryAfter = "60";
                await Results.Problem(statusCode: 429, title: "Too many requests.").ExecuteAsync(context); return;
            }
        }
        try
        {
            if (request.Method is "POST" or "PATCH" or "PUT")
            {
                if (!request.HasJsonContentType() || request.Headers.ContentEncoding.Any(x => x != "identity"))
                { await Results.Problem(statusCode: 415, title: "Unsupported import body.").ExecuteAsync(context); return; }
                var limits = context.RequestServices.GetRequiredService<IOptions<ImportBoundaryLimits>>().Value;
                var cap = request.Path == "/api/imports/uploads" ? limits.UploadBytes : limits.CorrectionBytes;
                if (request.ContentLength > cap)
                { await Results.Problem(statusCode: 413, title: "Import body too large.").ExecuteAsync(context); return; }
                // Count the actual stream before minimal API JSON binding, including chunked requests.
                using var bounded = new MemoryStream();
                var buffer = new byte[16384]; int read;
                while ((read = await request.Body.ReadAsync(buffer, context.RequestAborted)) > 0)
                {
                    if (bounded.Length + read > cap)
                    { await Results.Problem(statusCode: 413, title: "Import body too large.").ExecuteAsync(context); return; }
                    await bounded.WriteAsync(buffer.AsMemory(0, read), context.RequestAborted);
                }
                bounded.Position = 0; var original = request.Body; request.Body = bounded;
                try { await next(context); } finally { request.Body = original; }
            }
            else await next(context);
        }
        catch (BadHttpRequestException error) when (!context.Response.HasStarted)
        { await Results.Problem(statusCode: error.StatusCode is 413 or 415 ? error.StatusCode : 400, title: "The import input is invalid.").ExecuteAsync(context); }
        catch (Exception) when (!context.Response.HasStarted && !context.RequestAborted.IsCancellationRequested)
        { await Results.Problem(statusCode: 503, title: "The import is temporarily unavailable.").ExecuteAsync(context); }
        finally { if (owner is not null) gate.Exit(owner); }
    });
}
