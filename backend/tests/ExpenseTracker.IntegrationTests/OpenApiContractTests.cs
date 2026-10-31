using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Xunit;

namespace ExpenseTracker.IntegrationTests;

public sealed class OpenApiContractTests
{
    [Fact]
    public async Task Categorization_contract_exposes_preview_apply_and_safe_rule_shapes()
    {
        using var factory = new TestApiFactory().WithWebHostBuilder(builder => builder.UseEnvironment("Development"));
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/openapi/v1.json");
        response.EnsureSuccessStatusCode();
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = document.RootElement;
        var paths = root.GetProperty("paths");
        Assert.True(paths.GetProperty("/api/categorization-rules").TryGetProperty("get", out _));
        Assert.True(paths.GetProperty("/api/categorization-rules").TryGetProperty("post", out _));
        Assert.True(paths.GetProperty("/api/categorization-rules/preview").TryGetProperty("post", out _));
        Assert.True(paths.GetProperty("/api/categorization-rules/{ruleId}/apply").TryGetProperty("post", out _));
        Assert.True(paths.GetProperty("/api/categorization-rules/{ruleId}").TryGetProperty("patch", out _));
        Assert.True(paths.GetProperty("/api/categorization-rules/{ruleId}").TryGetProperty("delete", out _));
        var rule = root.GetProperty("components").GetProperty("schemas")
            .GetProperty("CategorizationRuleResponse").GetProperty("properties");
        Assert.False(rule.TryGetProperty("ownerKey", out _));
        var priorityType = rule.GetProperty("priority").GetProperty("type");
        Assert.True(priorityType.ValueKind == JsonValueKind.String
            ? priorityType.GetString() == "integer"
            : priorityType.EnumerateArray().Any(x => x.GetString() == "integer"));
    }

    [Fact]
    public async Task Import_contract_has_decimal_strings_bounded_workflow_routes_and_separate_counts()
    {
        using var factory = new TestApiFactory().WithWebHostBuilder(builder => builder.UseEnvironment("Development"));
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/openapi/v1.json"); response.EnsureSuccessStatusCode();
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = document.RootElement; var paths = root.GetProperty("paths");
        foreach (var path in new[] { "/api/imports/sources", "/api/imports/sources/{id}", "/api/imports/sources/{sourceId}/profiles", "/api/imports/profiles/{id}", "/api/imports/uploads", "/api/imports/drafts/{id}", "/api/imports/drafts/{id}/preview", "/api/imports/drafts/{id}/rows", "/api/imports/drafts/{id}/confirm", "/api/imports/jobs/{id}", "/api/imports/jobs/{id}/rows", "/api/imports/jobs/{id}/retry" }) Assert.True(paths.TryGetProperty(path, out _), path);
        var schemas = root.GetProperty("components").GetProperty("schemas");
        Assert.Equal("string", schemas.GetProperty("ImportFinancialContract").GetProperty("properties").GetProperty("amount").GetProperty("type").GetString());
        var job = schemas.GetProperty("ImportJobResponse").GetProperty("properties");
        foreach (var count in new[] { "total", "pending", "accepted", "duplicate", "rejected", "correctedAccepted" }) Assert.True(job.TryGetProperty(count, out _));
        var row = schemas.GetProperty("ImportPreviewRowResponse").GetProperty("properties");
        foreach (var field in new[] { "original", "proposal", "categoryId", "note", "correctionApplied", "identityReview" }) Assert.True(row.TryGetProperty(field, out _));
        var upload = paths.GetProperty("/api/imports/uploads").GetProperty("post").GetProperty("responses");
        foreach (var status in new[] { "400", "401", "404", "409", "410", "413", "415", "429" }) Assert.True(upload.TryGetProperty(status, out _));
    }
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
