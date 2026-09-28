using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.JavaScript;
using Aspire.Hosting.Testing;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace ExpenseTracker.AppHost.Tests;

public sealed class AppHostContractTests
{
    [Fact]
    public async Task ApplicationResourcesHaveExpectedNamesAndHealthGates()
    {
        await using var builder = await CreateBuilderAsync();

        var mongo = Resource(builder, "mongodb");
        var api = Resource(builder, "api");
        var web = Resource(builder, "web");

        Assert.IsType<MongoDBServerResource>(mongo);
        Assert.IsType<ProjectResource>(api);
        Assert.Contains("JavaScript", web.GetType().Name, StringComparison.Ordinal);
        Assert.Equal(new[] { "api", "mongodb", "web" },
            builder.Resources.Where(r => r is MongoDBServerResource or ProjectResource ||
                r.GetType().Name == "JavaScriptAppResource")
                .Select(r => r.Name).OrderBy(name => name).ToArray());

        Assert.NotEmpty(mongo.Annotations.OfType<HealthCheckAnnotation>());
        Assert.Equal(2, api.Annotations.OfType<HealthCheckAnnotation>().Count());
#pragma warning disable ASPIREPROBES001
        Assert.Equal(
            new[] { (ProbeType.Liveness, "/alive"), (ProbeType.Readiness, "/health") },
            api.Annotations.OfType<EndpointProbeAnnotation>()
                .OrderBy(probe => probe.Path)
                .Select(probe => (probe.Type, probe.Path)));
#pragma warning restore ASPIREPROBES001
        Assert.NotEmpty(web.Annotations.OfType<HealthCheckAnnotation>());
        Assert.Contains(api.Annotations.OfType<EndpointAnnotation>(), endpoint =>
            endpoint.Name == "http" && endpoint.Port == 5000);
        Assert.Contains(web.Annotations.OfType<EndpointAnnotation>(), endpoint =>
            endpoint.Name == "http" && endpoint.Port == 3000);
        Assert.Equal(new[] { ("mongodb", WaitType.WaitUntilHealthy) },
            api.Annotations.OfType<WaitAnnotation>()
                .Select(wait => (wait.Resource.Name, wait.WaitType)));
        Assert.Equal(
            new[] { ("api", WaitType.WaitUntilHealthy), ("web-installer", WaitType.WaitForCompletion) },
            web.Annotations.OfType<WaitAnnotation>()
                .OrderBy(wait => wait.Resource.Name)
                .Select(wait => (wait.Resource.Name, wait.WaitType)));
    }

    [Fact]
    public async Task MongoCredentialsAndStorageArePrivateAndPersistent()
    {
        await using var builder = await CreateBuilderAsync();
        var mongo = Assert.IsType<MongoDBServerResource>(Resource(builder, "mongodb"));
        var database = Assert.Single(builder.Resources.OfType<MongoDBDatabaseResource>());
        var secretParameters = builder.Resources.OfType<ParameterResource>().Where(p => p.Secret).ToArray();

        Assert.Equal(2, secretParameters.Length);
        Assert.Contains(secretParameters, parameter => parameter == mongo.UserNameParameter);
        Assert.Contains(secretParameters, parameter => parameter == mongo.PasswordParameter);
        Assert.Equal("expense_tracker", database.DatabaseName);
        Assert.Contains(mongo.Annotations.OfType<ContainerMountAnnotation>(), mount =>
            mount.Type == ContainerMountType.Volume &&
            mount.Source == "mongodb-data" &&
            mount.Target == "/data/db" &&
            !mount.IsReadOnly);
    }

    [Fact]
    public async Task ApiAndWebReceiveOnlyTheirPrivateRuntimeContract()
    {
        await using var builder = await CreateBuilderAsync();
        var api = Resource(builder, "api");
        var web = Resource(builder, "web");
        var database = Assert.Single(builder.Resources.OfType<MongoDBDatabaseResource>());

        Assert.Contains(api.Annotations.OfType<ResourceRelationshipAnnotation>(), reference =>
            reference.Type == "Reference" && ReferenceEquals(reference.Resource, database));
        // KnownRelationshipTypes.Reference is internal; the annotation exposes its value.
        var webReferences = web.Annotations.OfType<ResourceRelationshipAnnotation>()
            .Where(reference => reference.Type == "Reference").ToArray();
        Assert.NotEmpty(webReferences);
        Assert.All(webReferences, reference => Assert.Same(api, reference.Resource));

        var apiEnvironment = await ReadEnvironmentAsync(api);
        var webEnvironment = await ReadEnvironmentAsync(web);

        Assert.Equal("expense-tracker-api", apiEnvironment["OTEL_SERVICE_NAME"]);
        Assert.Equal("expense-tracker-web", webEnvironment["OTEL_SERVICE_NAME"]);
        Assert.Contains("MongoDb__ConnectionString", apiEnvironment.Keys);
        Assert.Contains("MongoDb__DatabaseName", apiEnvironment.Keys);
        Assert.Equal("expense_tracker", apiEnvironment["MongoDb__DatabaseName"]);
        Assert.Contains("mongodb", apiEnvironment["MongoDb__ConnectionString"], StringComparison.Ordinal);
        Assert.Contains("API_BASE_URL", webEnvironment.Keys);
        Assert.Contains("api", webEnvironment["API_BASE_URL"], StringComparison.Ordinal);
        Assert.DoesNotContain(apiEnvironment.Keys, key => key.StartsWith("ConnectionStrings__", StringComparison.Ordinal));
        Assert.DoesNotContain(webEnvironment.Keys, key => key.StartsWith("MongoDb__", StringComparison.Ordinal));
        Assert.DoesNotContain(webEnvironment.Keys, key => key.StartsWith("NEXT_PUBLIC_", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WebRunsNpmFromFrontendAndExportsOtlpHttpJson()
    {
        await using var builder = await CreateBuilderAsync();
        var web = Assert.IsType<JavaScriptAppResource>(Resource(builder, "web"));

        Assert.Equal("npm", web.Command);
        Assert.Equal(Path.GetFullPath("../../../frontend", builder.AppHostDirectory),
            Path.GetFullPath(web.WorkingDirectory));
        Assert.Equal("npm", web.Annotations.OfType<JavaScriptPackageManagerAnnotation>().Last().ExecutableName);
        Assert.Equal("run", web.Annotations.OfType<JavaScriptPackageManagerAnnotation>().Last().ScriptCommand);
        Assert.Equal("dev", web.Annotations.OfType<JavaScriptRunScriptAnnotation>().Last().ScriptName);
        Assert.Equal(new[] { "ci" }, web.Annotations.OfType<JavaScriptInstallCommandAnnotation>().Last().Args);
        Assert.Equal(OtlpProtocol.HttpJson,
            web.Annotations.OfType<OtlpExporterAnnotation>().Last().RequiredProtocol);
    }

    private static async Task<IDistributedApplicationTestingBuilder> CreateBuilderAsync() =>
        await DistributedApplicationTestingBuilder.CreateAsync<Projects.ExpenseTracker_AppHost>();

    private static IResource Resource(IDistributedApplicationTestingBuilder builder, string name) =>
        Assert.Single(builder.Resources, resource => resource.Name == name);

    private static async Task<Dictionary<string, string>> ReadEnvironmentAsync(IResource resource)
    {
        var configuration = await ExecutionConfigurationBuilder.Create(resource)
            .WithEnvironmentVariablesConfig()
            .BuildAsync(new(DistributedApplicationOperation.Publish), NullLogger.Instance, CancellationToken.None);
        Assert.Null(configuration.Exception);
        return configuration.EnvironmentVariables.ToDictionary();
    }
}
