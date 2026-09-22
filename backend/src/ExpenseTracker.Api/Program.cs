using ExpenseTracker.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.Configuration
    .AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: false)
    .AddEnvironmentVariables()
    .AddCommandLine(args);

builder.Services
    .AddOptions<MongoDbOptions>()
    .Bind(builder.Configuration.GetRequiredSection(MongoDbOptions.SectionName))
    .Validate(
        options => !string.IsNullOrWhiteSpace(options.ConnectionString),
        "MongoDb:ConnectionString is required.")
    .Validate(
        options => !string.IsNullOrWhiteSpace(options.DatabaseName),
        "MongoDb:DatabaseName is required.")
    .ValidateOnStart();

builder.Services.AddHealthChecks();
builder.Services.AddOpenApi();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapGet("/", () => Results.Ok(new
{
    service = "ExpenseTracker.Api",
    status = "running"
}));

app.MapHealthChecks("/health");

app.Run();

public partial class Program
{
}
