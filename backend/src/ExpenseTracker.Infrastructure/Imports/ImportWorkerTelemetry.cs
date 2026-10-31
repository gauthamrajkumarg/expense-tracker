using System.Diagnostics.Metrics;
namespace ExpenseTracker.Infrastructure.Imports;

internal static class ImportWorkerTelemetry
{
    private static readonly Meter Meter = new("ExpenseTracker.Imports");
    private static readonly Counter<long> Events = Meter.CreateCounter<long>("import.worker.events");
    internal static void Record(string phase, string outcome) => Events.Add(1, new KeyValuePair<string, object?>("phase", phase), new KeyValuePair<string, object?>("outcome", outcome));
}
