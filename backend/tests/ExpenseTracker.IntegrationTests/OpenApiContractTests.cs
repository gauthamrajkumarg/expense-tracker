using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Xunit;

namespace ExpenseTracker.IntegrationTests;

public sealed class OpenApiContractTests
{
    [Fact]
    public async Task DevelopmentDocumentDescribesNamedStatusResponse()
    {
        using var factory = new TestApiFactory().WithWebHostBuilder(builder =>
            builder.UseEnvironment("Development"));
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = document.RootElement;
        Assert.False(root.GetProperty("paths").TryGetProperty("/", out _));
        var operation = root.GetProperty("paths").GetProperty("/api/status").GetProperty("get");
        Assert.Equal("GetApiStatus", operation.GetProperty("operationId").GetString());

        var success = operation.GetProperty("responses").GetProperty("200");
        var responseSchema = success.GetProperty("content")
            .GetProperty("application/json")
            .GetProperty("schema");
        Assert.Equal("#/components/schemas/ApiStatusResponse", responseSchema.GetProperty("$ref").GetString());

        var properties = root.GetProperty("components")
            .GetProperty("schemas")
            .GetProperty("ApiStatusResponse")
            .GetProperty("properties");
        Assert.Equal("string", properties.GetProperty("service").GetProperty("type").GetString());
        Assert.Equal("string", properties.GetProperty("status").GetProperty("type").GetString());
    }

    [Fact]
    public async Task OpenApiDocumentDoesNotProbeMongoDbReadiness()
    {
        using var factory = new TestApiFactory(_ =>
            throw new InvalidOperationException("OpenAPI generation must not probe MongoDB."))
            .WithWebHostBuilder(builder => builder.UseEnvironment("Development"));
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/openapi/v1.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
