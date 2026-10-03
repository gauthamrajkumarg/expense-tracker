using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Net.Http.Headers;
using Xunit;

namespace ExpenseTracker.IntegrationTests;

public sealed class AuthenticationTelemetryTests
{
    [Fact]
    public async Task BearerFailuresExportOnlySafeCategoryAndDuration()
    {
        var records = new ConcurrentBag<(double Duration, KeyValuePair<string, object?>[] Tags)>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, observer) =>
        {
            if (instrument.Meter.Name == "ExpenseTracker.Authentication") observer.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<double>((_, duration, tags, _) => records.Add((duration, tags.ToArray())));
        listener.Start();
        using var factory = new TestApiFactory();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "private-token-subject-cookie-code");
        using var response = await client.GetAsync(TestApiFactory.ProtectedEndpoint);
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains(records, record => record.Tags.Any(tag => tag.Key == "category" && Equals(tag.Value, "invalid_credentials")));
        foreach (var record in records)
        {
            Assert.InRange(record.Duration, 0, 300_000);
            Assert.All(record.Tags, tag => Assert.Contains(tag.Key, new[] { "operation", "category" }));
            Assert.DoesNotContain("private", string.Join(" ", record.Tags.Select(tag => tag.Value)));
        }
    }
}
