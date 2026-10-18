using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace ExpenseTracker.Application.Transactions;

// Only bounded classifications enter telemetry. Never attach exceptions or financial content.
internal sealed class NormalizationTelemetry : IDisposable
{
    private static readonly ActivitySource Source = new(TransactionNormalizationService.TelemetryName);
    private static readonly Meter Meter = new(TransactionNormalizationService.TelemetryName);
    private static readonly Histogram<double> Duration = Meter.CreateHistogram<double>("normalization.duration", "s");
    private readonly long started = Stopwatch.GetTimestamp();
    private readonly Activity? activity = Source.StartActivity("transaction.normalize");
    private readonly string provider;
    private readonly string classification;
    private string outcome = "failed";
    private string cache = "bypass";

    internal NormalizationTelemetry(string provider, bool sameCurrency)
    {
        this.provider = sameCurrency ? "same-currency" : provider switch
        { "deterministic-fixture" or "not-configured" => provider, _ => "other" };
        classification = sameCurrency ? "same_currency" : "cross_currency";
    }
    internal void Cache(string value) => cache = value is "hit" or "miss" or "replay" ? value : "bypass";
    internal void Complete(string value) => outcome = value is "available" or "same_currency" or "stale" or "unavailable" or "canceled" ? value : "failed";
    public void Dispose()
    {
        TagList tags = new() { { "provider", provider }, { "outcome", outcome }, { "cache", cache }, { "classification", classification } };
        foreach (var tag in tags) activity?.SetTag(tag.Key, tag.Value);
        Duration.Record(Stopwatch.GetElapsedTime(started).TotalSeconds, tags);
        activity?.Dispose();
    }
}

// Covers failures before the normalization activity starts, including source and operation reads.
// The boundary and outcome are fixed classifications; never attach exception or ledger content.
internal static class NormalizationBoundaryTelemetry
{
    private static readonly Meter Meter = new(TransactionNormalizationService.TelemetryName);
    private static readonly Counter<long> Failures = Meter.CreateCounter<long>("normalization.boundary.failures");

    internal static void Record(string boundary, string outcome)
    {
        TagList tags = new()
        {
            { "boundary", boundary == "read" ? "read" : "write" },
            { "outcome", outcome == "canceled" ? "canceled" : "failed" }
        };
        Failures.Add(1, tags);
    }
}
