using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace ExpenseTracker.Api.Authentication;

internal static class AuthenticationTelemetry
{
    public const string MeterName = "ExpenseTracker.Authentication";
    private static readonly Meter Meter = new(MeterName);
    private static readonly Histogram<double> Duration = Meter.CreateHistogram<double>("auth.duration", "ms");
    private static readonly object StartKey = new();

    public static void Start(HttpContext context) => context.Items[StartKey] = Stopwatch.GetTimestamp();
    public static void Complete(HttpContext context, string category)
    {
        if (category is not ("success" or "invalid_credentials") || context.Items[StartKey] is not long start) return;
        context.Items.Remove(StartKey);
        Duration.Record(Math.Min(300_000, Stopwatch.GetElapsedTime(start).TotalMilliseconds),
            new KeyValuePair<string, object?>("operation", "bearer_validation"),
            new KeyValuePair<string, object?>("category", category));
    }
}
