using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Xunit;

namespace ExpenseTracker.IntegrationTests;

public sealed class ApiHealthTests
{
    [Fact]
    public async Task HealthyDataStoreMakesReadinessAndLivenessHealthy()
    {
        using var factory = new TestApiFactory();
        using var client = factory.CreateClient();

        using var readiness = await client.GetAsync("/health");
        using var liveness = await client.GetAsync("/alive");

        Assert.Equal(HttpStatusCode.OK, readiness.StatusCode);
        Assert.Equal(HttpStatusCode.OK, liveness.StatusCode);
    }

    [Fact]
    public async Task FailedDataStoreMakesOnlyReadinessUnhealthy()
    {
        using var factory = new TestApiFactory(_ => Task.FromResult(false));
        using var client = factory.CreateClient();

        using var readiness = await client.GetAsync("/health");
        using var liveness = await client.GetAsync("/alive");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, readiness.StatusCode);
        Assert.Equal(HttpStatusCode.OK, liveness.StatusCode);
    }

    [Fact]
    public async Task SlowDataStoreProbeIsBoundedToFiveSeconds()
    {
        using var factory = new TestApiFactory(async cancellationToken =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return true;
        });
        using var client = factory.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(10);
        var timer = Stopwatch.StartNew();

        using var response = await client.GetAsync("/health");
        timer.Stop();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.InRange(timer.Elapsed, TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(8));
    }

    [Fact]
    public async Task StatusReturnsStaticApplicationPayloadWithoutConfiguration()
    {
        const string connectionString = "mongodb://user:private-password@localhost:27017";
        using var factory = new TestApiFactory(configuration: new Dictionary<string, string?>
        {
            ["MongoDb:ConnectionString"] = connectionString,
            ["MongoDb:DatabaseName"] = "private_database"
        });
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/status");
        var body = await response.Content.ReadAsStringAsync();
        using var json = JsonDocument.Parse(body);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("ExpenseTracker.Api", json.RootElement.GetProperty("service").GetString());
        Assert.Equal("running", json.RootElement.GetProperty("status").GetString());
        Assert.DoesNotContain(connectionString, body);
        Assert.DoesNotContain("private_database", body);
    }

    [Fact]
    public void MissingMongoDbSettingsFailStartupWithKeyNames()
    {
        using var factory = new TestApiFactory(configuration: new Dictionary<string, string?>());

        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains("MongoDb:ConnectionString", error.ToString());
        Assert.Contains("MongoDb:DatabaseName", error.ToString());
    }

    [Fact]
    public void BlankMongoDbSettingsFailStartupWithBothKeyNames()
    {
        using var factory = new TestApiFactory(configuration: new Dictionary<string, string?>
        {
            ["MongoDb:ConnectionString"] = " ",
            ["MongoDb:DatabaseName"] = ""
        });

        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains("MongoDb:ConnectionString", error.ToString());
        Assert.Contains("MongoDb:DatabaseName", error.ToString());
    }

    [Fact]
    public void MalformedMongoDbConnectionStringFailsStartupWithoutExposingValue()
    {
        const string connectionString = "not-a-mongodb-url:private-password";
        using var factory = new TestApiFactory(configuration: new Dictionary<string, string?>
        {
            ["MongoDb:ConnectionString"] = connectionString,
            ["MongoDb:DatabaseName"] = "expense_tracker_test"
        });

        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains("MongoDb:ConnectionString", error.ToString());
        Assert.DoesNotContain(connectionString, error.ToString());
    }
}

