using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry;
using OpenTelemetry.Instrumentation.AspNetCore;
using OpenTelemetry.Trace;
using Xunit;

namespace ExpenseTracker.IntegrationTests;

public sealed class HttpTracePrivacyTests
{
    [Fact]
    public async Task Exported_request_span_excludes_raw_urls_but_retains_route_method_and_status()
    {
        const string transaction = "8b04e991-f07f-4ac3-9676-a75cd05dd459";
        const string query = "private-query-marker";
        var traceId = ActivityTraceId.CreateRandom();
        var exporter = new CapturingExporter();
        using var original = new TestApiFactory();
        using var factory = original.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.Configure<AspNetCoreTraceInstrumentationOptions>(options =>
                options.EnrichWithHttpRequest = (activity, request) =>
                {
                    // Older/configured instrumentation can emit aliases alongside current semantic conventions.
                    foreach (var alias in new[] { "url.full", "http.url", "http.target", "http.path", "http.query", "url.query" })
                        activity.SetTag(alias, $"https://example.test{request.Path}{request.QueryString}");
                    activity.SetTag("user_agent.original", "private-user-agent");
                });
            services.AddOpenTelemetry().WithTracing(tracing =>
                tracing.AddProcessor(new SimpleActivityExportProcessor(exporter)));
        }));
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("traceparent", $"00-{traceId}-0123456789abcdef-01");
        using var response = await client.GetAsync($"/api/transactions/{transaction}?note={query}");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        factory.Services.GetRequiredService<TracerProvider>().ForceFlush();
        var span = Assert.Single(exporter.Spans, span => span.TraceId == traceId && span.Kind == ActivityKind.Server &&
            span.Tags.Any(tag => tag.Key == "http.route" && Equals(tag.Value, "/api/transactions/{transactionId:guid}")));
        Assert.Contains(span.Tags, tag => tag.Key == "http.request.method" && Equals(tag.Value, "GET"));
        Assert.Contains(span.Tags, tag => tag.Key == "http.response.status_code" && Convert.ToInt32(tag.Value) == 401);
        var exported = span.Name + string.Join(" ", span.Tags.Select(tag => $"{tag.Key}={tag.Value}"));
        Assert.DoesNotContain(transaction, exported);
        Assert.DoesNotContain(query, exported);
        Assert.DoesNotContain("private-user-agent", exported);
        Assert.DoesNotContain(span.Tags, tag => new[] { "url.path", "url.query", "url.full", "http.url", "http.target", "http.path", "http.query" }.Contains(tag.Key));
    }

    private sealed class CapturingExporter : BaseExporter<Activity>
    {
        public ConcurrentBag<(ActivityTraceId TraceId, ActivityKind Kind, string Name, KeyValuePair<string, object?>[] Tags)> Spans { get; } = [];
        public override ExportResult Export(in Batch<Activity> batch)
        {
            foreach (var activity in batch) Spans.Add((activity.TraceId, activity.Kind, activity.DisplayName, activity.TagObjects.ToArray()));
            return ExportResult.Success;
        }
    }
}

