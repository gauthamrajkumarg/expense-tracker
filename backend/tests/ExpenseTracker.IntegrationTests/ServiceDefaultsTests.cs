using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using ExpenseTracker.Application.Abstractions;
using ExpenseTracker.Api.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Trace;
using Xunit;

namespace ExpenseTracker.IntegrationTests;

public sealed class ServiceDefaultsTests
{
    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task HealthEndpointsRemainAvailableInLocalHostEnvironments(string environment)
    {
        using var factory = new ServiceDefaultsFactory(environment);
        using var client = factory.CreateClient();

        using var readiness = await client.GetAsync("/health");
        using var liveness = await client.GetAsync("/alive");

        Assert.Equal(HttpStatusCode.OK, readiness.StatusCode);
        Assert.Equal(HttpStatusCode.OK, liveness.StatusCode);
    }

    [Theory]
    [InlineData(null, "expense-tracker-api")]
    [InlineData("custom-api", "custom-api")]
    public void ServiceNameDefaultsOnlyWhenNotExplicitlyConfigured(string? configured, string expected)
    {
        using var factory = new ServiceDefaultsFactory(
            "Production",
            new Dictionary<string, string?> { ["OTEL_SERVICE_NAME"] = configured });

        _ = factory.CreateClient();

        Assert.Equal(expected, factory.Services.GetRequiredService<IConfiguration>()["OTEL_SERVICE_NAME"]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task CollectorConfigurationDoesNotGateApiAvailability(string? endpoint)
    {
        using var factory = new ServiceDefaultsFactory(
            "Production",
            new Dictionary<string, string?> { ["OTEL_EXPORTER_OTLP_ENDPOINT"] = endpoint });
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/status");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData(null, null, null, 512, 128, 2_000)]
    [InlineData("768", "192", "3250", 768, 192, 3_250)]
    public void TraceBatchSettingsUseBoundedDefaultsUnlessCallerOverrides(
        string? configuredQueue,
        string? configuredBatch,
        string? configuredTimeout,
        int expectedQueue,
        int expectedBatch,
        int expectedTimeout)
    {
        using var factory = new ServiceDefaultsFactory(
            "Production",
            new Dictionary<string, string?>
            {
                ["OTEL_EXPORTER_OTLP_ENDPOINT"] = "http://127.0.0.1:1",
                ["OTEL_BSP_MAX_QUEUE_SIZE"] = configuredQueue,
                ["OTEL_BSP_MAX_EXPORT_BATCH_SIZE"] = configuredBatch,
                ["OTEL_BSP_EXPORT_TIMEOUT"] = configuredTimeout
            });
        using var client = factory.CreateClient();

        var configuration = factory.Services.GetRequiredService<IConfiguration>();
        var options = factory.Services
            .GetRequiredService<IOptionsMonitor<BatchExportActivityProcessorOptions>>()
            .CurrentValue;

        Assert.Equal(expectedQueue.ToString(), configuration["OTEL_BSP_MAX_QUEUE_SIZE"]);
        Assert.Equal(expectedBatch.ToString(), configuration["OTEL_BSP_MAX_EXPORT_BATCH_SIZE"]);
        Assert.Equal(expectedTimeout.ToString(), configuration["OTEL_BSP_EXPORT_TIMEOUT"]);
        Assert.Equal(expectedQueue, options.MaxQueueSize);
        Assert.Equal(expectedBatch, options.MaxExportBatchSize);
        Assert.Equal(expectedTimeout, options.ExporterTimeoutMilliseconds);
    }

    [Fact]
    public async Task ApiAndHealthRemainAvailableAfterCollectorRejectsExport()
    {
        var exportRejected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var collectorBuilder = WebApplication.CreateBuilder();
        collectorBuilder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        await using var collector = collectorBuilder.Build();
        collector.MapPost("/{**path}", async context =>
        {
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            await context.Response.CompleteAsync();
            if (context.Request.Path.StartsWithSegments("/v1/traces"))
            {
                exportRejected.TrySetResult();
            }
        });
        await collector.StartAsync();

        using var factory = new ServiceDefaultsFactory(
            "Production",
            new Dictionary<string, string?>
            {
                ["OTEL_EXPORTER_OTLP_ENDPOINT"] = collector.Urls.Single(),
                ["OTEL_EXPORTER_OTLP_PROTOCOL"] = "http/protobuf",
                ["OTEL_BSP_SCHEDULE_DELAY"] = "100"
            });
        using var client = factory.CreateClient();

        using var initialStatus = await client.GetAsync("/api/status");
        Assert.Equal(HttpStatusCode.OK, initialStatus.StatusCode);

        await exportRejected.Task.WaitAsync(TimeSpan.FromSeconds(15));

        using var laterStatus = await client.GetAsync("/api/status");
        using var readiness = await client.GetAsync("/health");
        using var liveness = await client.GetAsync("/alive");
        Assert.Equal(HttpStatusCode.OK, laterStatus.StatusCode);
        Assert.Equal(HttpStatusCode.OK, readiness.StatusCode);
        Assert.Equal(HttpStatusCode.OK, liveness.StatusCode);
    }

    [Fact]
    public async Task HealthRequestsDoNotCreateServerSpansOrExportPrivateValues()
    {
        const string secretHeader = "Bearer private-token";
        const string connectionString = "mongodb://user:private-password@localhost:27017";
        const string userAgent = "expense-tracker-private-user-agent-8675309";
        const string search = "SyntheticPrivateMerchant-87.65";
        var traceId = ActivityTraceId.CreateRandom();
        var spanProcessor = new CapturingProcessor();
        var logProcessor = new CapturingLogProcessor();
        using var factory = new ServiceDefaultsFactory(
            "Production",
            new Dictionary<string, string?>
            {
                ["MongoDb:ConnectionString"] = connectionString
            },
            spanProcessor,
            logProcessor);
        using var client = factory.CreateClient();

        using var statusRequest = new HttpRequestMessage(HttpMethod.Get, $"/api/status?query={search}");
        statusRequest.Headers.TryAddWithoutValidation("Authorization", secretHeader);
        statusRequest.Headers.TryAddWithoutValidation("User-Agent", userAgent);
        statusRequest.Headers.TryAddWithoutValidation("traceparent", $"00-{traceId}-{ActivitySpanId.CreateRandom()}-01");
        using var status = await client.SendAsync(statusRequest);
        using var readinessRequest = new HttpRequestMessage(HttpMethod.Get, "/health");
        readinessRequest.Headers.TryAddWithoutValidation("traceparent", $"00-{traceId}-{ActivitySpanId.CreateRandom()}-01");
        using var readiness = await client.SendAsync(readinessRequest);
        using var livenessRequest = new HttpRequestMessage(HttpMethod.Get, "/alive");
        livenessRequest.Headers.TryAddWithoutValidation("traceparent", $"00-{traceId}-{ActivitySpanId.CreateRandom()}-01");
        using var liveness = await client.SendAsync(livenessRequest);
        factory.Services.GetRequiredService<ILogger<ServiceDefaultsTests>>()
            .LogWarning("Telemetry observer active");

        Assert.Equal(HttpStatusCode.OK, status.StatusCode);
        Assert.Equal(HttpStatusCode.OK, readiness.StatusCode);
        Assert.Equal(HttpStatusCode.OK, liveness.StatusCode);
        var serverSpans = spanProcessor.Activities
            .Where(activity => activity.Kind == ActivityKind.Server && activity.TraceId == traceId)
            .ToArray();
        Assert.Single(serverSpans);
        Assert.Contains("/api/status", serverSpans[0].DisplayName);
        var exportedTags = string.Join(" ", serverSpans[0].TagObjects.Select(tag => $"{tag.Key}={tag.Value}"));
        Assert.DoesNotContain("user_agent.original", exportedTags);
        Assert.DoesNotContain(userAgent, exportedTags);
        Assert.DoesNotContain(secretHeader, exportedTags);
        Assert.DoesNotContain(connectionString, exportedTags);
        Assert.DoesNotContain(search, exportedTags);
        Assert.DoesNotContain("Healthy", exportedTags);
        Assert.Contains(logProcessor.Entries, entry => entry.Contains("Telemetry observer active"));
        var exportedLogs = string.Join(" ", logProcessor.Entries);
        Assert.DoesNotContain(userAgent, exportedLogs);
        Assert.DoesNotContain(secretHeader, exportedLogs);
        Assert.DoesNotContain(connectionString, exportedLogs);
        Assert.DoesNotContain(search, exportedLogs);
        Assert.DoesNotContain("Healthy", exportedLogs);
    }

    private sealed class ServiceDefaultsFactory(
        string environment,
        IReadOnlyDictionary<string, string?>? overrides = null,
        CapturingProcessor? spanProcessor = null,
        CapturingLogProcessor? logProcessor = null) : WebApplicationFactory<Program>
    {
        protected override IHost CreateHost(IHostBuilder builder)
        {
            builder.ConfigureHostConfiguration(configuration =>
            {
                var values = new Dictionary<string, string?>
                {
                    ["MongoDb:ConnectionString"] = "mongodb://localhost:27017",
                    ["MongoDb:DatabaseName"] = "expense_tracker_test",
                    ["Authentication:Issuer"] = TestApiFactory.Issuer,
                    ["Authentication:MetadataAddress"] = $"{TestApiFactory.MetadataIssuer}/.well-known/openid-configuration",
                    ["Authentication:Audience"] = TestApiFactory.Audience,
                    ["KeycloakAdmin:BaseUrl"] = "https://internal-identity.example.test",
                    ["KeycloakAdmin:Realm"] = "expense-tracker",
                    ["KeycloakAdmin:ClientId"] = "test-session-admin",
                    ["KeycloakAdmin:ClientSecret"] = "test-only-client-secret",
                    ["ConnectionStrings:redis"] = "localhost:6379"
                };
                if (overrides is not null)
                {
                    foreach (var entry in overrides)
                    {
                        if (entry.Value is not null)
                        {
                            values[entry.Key] = entry.Value;
                        }
                    }
                }

                configuration.AddInMemoryCollection(values);
            });
            return base.CreateHost(builder);
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(environment);
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IDataStoreReadiness>();
                services.AddSingleton<IDataStoreReadiness>(new HealthyDataStore());
                services.RemoveAll<AuthenticationReadinessHealthCheck>();
                services.AddSingleton<AuthenticationReadinessHealthCheck>(provider => new(
                    new HttpClient(new TestApiFactory.ReadinessHandler()), provider.GetRequiredService<IConfiguration>()));
                services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
                    options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(
                        new OpenIdConnectConfiguration { Issuer = TestApiFactory.Issuer }));
                if (spanProcessor is not null)
                {
                    services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddProcessor(spanProcessor));
                }

                if (logProcessor is not null)
                {
                    services.Configure<OpenTelemetryLoggerOptions>(logging => logging.AddProcessor(logProcessor));
                }
            });
        }
    }

    private sealed class HealthyDataStore : IDataStoreReadiness
    {
        public Task<bool> CheckAsync(CancellationToken cancellationToken) => Task.FromResult(true);
    }

    private sealed class CapturingProcessor : BaseProcessor<Activity>
    {
        public ConcurrentBag<Activity> Activities { get; } = [];

        public override void OnEnd(Activity activity) => Activities.Add(activity);
    }

    private sealed class CapturingLogProcessor : BaseProcessor<LogRecord>
    {
        public ConcurrentBag<string> Entries { get; } = [];

        public override void OnEnd(LogRecord record)
        {
            var attributes = record.Attributes is null
                ? string.Empty
                : string.Join(" ", record.Attributes.Select(attribute => $"{attribute.Key}={attribute.Value}"));
            Entries.Add($"{record.Body} {record.FormattedMessage} {attributes} {record.Exception?.Message}");
        }
    }
}

