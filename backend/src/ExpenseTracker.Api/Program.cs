using ExpenseTracker.Api.Authentication;
using ExpenseTracker.Api.Contracts;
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
builder.Services.AddApiAuthentication(builder.Configuration, builder.Environment);
builder.Services.AddAccountSessionRateLimiting();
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

var app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapDefaultEndpoints();
app.MapAccountSessionEndpoints();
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

