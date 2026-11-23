using ExpenseTracker.Api.Authentication;
using ExpenseTracker.Api.Contracts;
using ExpenseTracker.Api.Configuration;
using ExpenseTracker.Api.Endpoints;
using ExpenseTracker.Application.Abstractions;
using ExpenseTracker.Infrastructure;
using Microsoft.Extensions.Diagnostics.HealthChecks;

var builder = WebApplication.CreateBuilder(args);

builder.Configuration
    .AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: false)
    .AddEnvironmentVariables()
    .AddCommandLine(args);

builder.AddServiceDefaults();
builder.Services.AddInfrastructure(builder.Configuration, builder.Environment.IsDevelopment());
builder.Services.AddLocalDemoData(builder.Configuration, builder.Environment.EnvironmentName);
if (DeterministicRateSettings.IsAllowed(builder.Environment.EnvironmentName))
{
    builder.Services.AddDeterministicHistoricalRates(File.ReadAllText(
        Path.Combine(builder.Environment.ContentRootPath, DeterministicRateSettings.FixtureRelativePath)));
}
builder.Services.AddApiAuthentication(builder.Configuration, builder.Environment);
builder.Services.AddAccountSessionRateLimiting();
builder.Services.AddTransactionInterpretation();
builder.Services.AddTransactionNormalizationRateLimiting();
builder.Services.AddImportHttp();
// Dedicated transport: no redirects, retries, credential logging or cached readiness.
builder.Services.AddSingleton(services => new AuthenticationReadinessHealthCheck(
    new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    { Timeout = TimeSpan.FromSeconds(5) }, services.GetRequiredService<IConfiguration>()));
builder.Services.AddHealthChecks()
    .AddCheck<AuthenticationReadinessHealthCheck>("authentication", timeout: TimeSpan.FromSeconds(5))
    .AddCheck<MongoDbHealthCheck>(
        "mongodb",
        failureStatus: HealthStatus.Unhealthy,
        timeout: TimeSpan.FromSeconds(5));
builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();

var app = builder.Build();

app.UseWhen(context => context.Request.Path.StartsWithSegments("/api/profile")
    || context.Request.Path.StartsWithSegments("/api/accounts")
    || context.Request.Path.StartsWithSegments("/api/categories")
    || context.Request.Path.StartsWithSegments("/api/transactions")
    || context.Request.Path.StartsWithSegments("/api/categorization-rules")
    || context.Request.Path.StartsWithSegments("/api/recurring-candidates")
    || context.Request.Path.StartsWithSegments("/api/budgets")
    || context.Request.Path.StartsWithSegments("/api/insights")
    || context.Request.Path.StartsWithSegments("/api/export"), profile =>
{
    profile.UseExceptionHandler(new ExceptionHandlerOptions
    {
        StatusCodeSelector = error => error is BadHttpRequestException requestError
            ? requestError.StatusCode : StatusCodes.Status500InternalServerError
    });
    profile.UseStatusCodePages(async status =>
        await Results.Problem(statusCode: status.HttpContext.Response.StatusCode).ExecuteAsync(status.HttpContext));
});
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.UseImportHttp();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapDefaultEndpoints();
app.MapAccountSessionEndpoints();
app.MapUserProfileEndpoints();
app.MapFinancialAccountEndpoints();
app.MapCategoryEndpoints();
app.MapTransactionEndpoints();
app.MapTransactionInterpretEndpoints();
app.MapImportEndpoints();
app.MapCategorizationEndpoints();
app.MapRecurringEndpoints();
app.MapInsightEndpoints();
app.MapExportEndpoints();
app.MapGet("/api/status", () => TypedResults.Ok(new ApiStatusResponse("ExpenseTracker.Api", "running")))
    .WithName("GetApiStatus")
    .Produces<ApiStatusResponse>(StatusCodes.Status200OK, "application/json");

app.Run();

public partial class Program
{
}

internal sealed class MongoDbHealthCheck(IDataStoreReadiness dataStore) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        return await dataStore.CheckAsync(cancellationToken)
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy();
    }
}
