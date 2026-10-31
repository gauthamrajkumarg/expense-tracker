using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Microsoft.Extensions.Hosting;

public static class Extensions
{
    private const string HealthPath = "/health";
    private const string AlivePath = "/alive";

    public static TBuilder AddServiceDefaults<TBuilder>(this TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        builder.ConfigureOpenTelemetry();
        builder.Services.AddHealthChecks()
            .AddCheck("self", () => HealthCheckResult.Healthy(), tags: ["live"]);
        builder.Services.AddServiceDiscovery();
        builder.Services.ConfigureHttpClientDefaults(http =>
        {
            http.AddStandardResilienceHandler();
            http.AddServiceDiscovery();
        });

        return builder;
    }

    public static TBuilder ConfigureOpenTelemetry<TBuilder>(this TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        if (string.IsNullOrWhiteSpace(builder.Configuration["OTEL_SERVICE_NAME"]))
        {
            builder.Configuration["OTEL_SERVICE_NAME"] = "expense-tracker-api";
        }

        var serviceName = builder.Configuration["OTEL_SERVICE_NAME"]!;
        var useOtlp = !string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]);
        if (useOtlp)
        {
            builder.Configuration["OTEL_BSP_MAX_QUEUE_SIZE"] ??= "512";
            builder.Configuration["OTEL_BSP_MAX_EXPORT_BATCH_SIZE"] ??= "128";
            builder.Configuration["OTEL_BSP_EXPORT_TIMEOUT"] ??= "2000";
        }

        builder.Logging.AddOpenTelemetry(logging =>
        {
            if (useOtlp)
            {
                logging.AddOtlpExporter((exporter, processor) =>
                {
                    exporter.TimeoutMilliseconds = 2_000;
                    processor.BatchExportProcessorOptions.MaxQueueSize = 512;
                    processor.BatchExportProcessorOptions.MaxExportBatchSize = 128;
                });
            }
        });

        builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(serviceName))
            .WithMetrics(metrics =>
            {
                metrics.AddMeter("ExpenseTracker.Authentication");
                metrics.AddMeter("ExpenseTracker.Normalization");
                metrics.AddMeter("ExpenseTracker.Imports");
                metrics.AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddRuntimeInstrumentation()
                    .AddProcessInstrumentation();

                if (useOtlp)
                {
                    metrics.AddOtlpExporter((exporter, reader) =>
                    {
                        exporter.TimeoutMilliseconds = 2_000;
                        reader.PeriodicExportingMetricReaderOptions.ExportTimeoutMilliseconds = 2_000;
                    });
                }
            })
            .WithTracing(tracing =>
            {
                tracing.AddSource(builder.Environment.ApplicationName)
                    .AddSource("ExpenseTracker.Normalization")
                    .AddAspNetCoreInstrumentation(options =>
                        options.Filter = context =>
                            !context.Request.Path.StartsWithSegments(HealthPath)
                            && !context.Request.Path.StartsWithSegments(AlivePath))
                    .AddHttpClientInstrumentation()
                    .AddProcessor(new RemoveSensitiveHttpAttributesProcessor());

                if (useOtlp)
                {
                    tracing.AddOtlpExporter(exporter => exporter.TimeoutMilliseconds = 2_000);
                }
            });

        return builder;
    }

    public static WebApplication MapDefaultEndpoints(this WebApplication app)
    {
        app.MapHealthChecks(HealthPath);
        app.MapHealthChecks(AlivePath, new HealthCheckOptions
        {
            Predicate = check => check.Tags.Contains("live")
        });

        return app;
    }

    private sealed class RemoveSensitiveHttpAttributesProcessor : BaseProcessor<Activity>
    {
        public override void OnEnd(Activity activity)
        {
            // Keep bounded http.route/method/status, never the raw URL or its aliases.
            foreach (var tag in new[] { "user_agent.original", "url.path", "url.query", "url.full",
                "http.url", "http.target", "http.path", "http.query" })
                activity.SetTag(tag, null);
        }
    }
}
