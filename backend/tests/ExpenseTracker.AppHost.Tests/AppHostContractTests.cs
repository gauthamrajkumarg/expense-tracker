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
        Assert.Equal(new[] { "api", "keycloak", "keycloak-postgres", "mongodb", "redis", "web" },
            builder.Resources.Where(r => r is ContainerResource or ProjectResource ||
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
#pragma warning disable ASPIREPROBES001
        Assert.Equal(new[] { (ProbeType.Liveness, "/health/live"), (ProbeType.Readiness, "/health/ready") },
            web.Annotations.OfType<EndpointProbeAnnotation>().OrderBy(probe => probe.Path).Select(probe => (probe.Type, probe.Path)));
#pragma warning restore ASPIREPROBES001
        Assert.Contains(api.Annotations.OfType<EndpointAnnotation>(), endpoint =>
            endpoint.Name == "http" && endpoint.Port == 5000);
        Assert.Contains(web.Annotations.OfType<EndpointAnnotation>(), endpoint =>
            endpoint.Name == "http" && endpoint.Port == 3000);
        Assert.Equal(new[] { ("keycloak", WaitType.WaitUntilHealthy), ("mongodb", WaitType.WaitUntilHealthy) },
            api.Annotations.OfType<WaitAnnotation>()
                .OrderBy(wait => wait.Resource.Name)
                .Select(wait => (wait.Resource.Name, wait.WaitType)));
        Assert.Equal(
            new[] { ("api", WaitType.WaitUntilHealthy), ("keycloak", WaitType.WaitUntilHealthy),
                ("redis", WaitType.WaitUntilHealthy), ("web-installer", WaitType.WaitForCompletion) },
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

        Assert.Equal(new[] { "keycloak-admin-password", "keycloak-db-password", "keycloak-session-admin-client-secret",
                "keycloak-web-client-secret", "mongodb-password", "mongodb-username", "redis-password", "session-encryption-key" },
            secretParameters.Select(parameter => parameter.Name).OrderBy(name => name));
        Assert.Contains(secretParameters, parameter => parameter == mongo.UserNameParameter);
        Assert.Contains(secretParameters, parameter => parameter == mongo.PasswordParameter);
        Assert.Equal("expense_tracker", database.DatabaseName);
        Assert.Contains(mongo.Annotations.OfType<ContainerMountAnnotation>(), mount =>
            mount.Type == ContainerMountType.Volume &&
            mount.Source == "mongodb-data" &&
            mount.Target == "/data/db" &&
            !mount.IsReadOnly);
        Assert.Equal("/bin/sh", mongo.Entrypoint);
        var arguments = new List<object>();
        foreach (var callback in mongo.Annotations.OfType<CommandLineArgsCallbackAnnotation>())
            await callback.Callback(new CommandLineArgsCallbackContext(arguments, mongo, CancellationToken.None));
        Assert.Equal(new object[] { "/ledger-entrypoint.sh" }, arguments);
        Assert.Contains(mongo.Annotations.OfType<ContainerMountAnnotation>(), mount =>
            mount.Target == "/ledger-entrypoint.sh" && mount.IsReadOnly);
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
        Assert.Equal(new[] { "api", "keycloak", "keycloak-web-client-secret", "redis", "redis-password", "session-encryption-key" },
            webReferences.Select(reference => reference.Resource.Name).Distinct().OrderBy(name => name));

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
        Assert.Equal("{redis.connectionString}", apiEnvironment["ConnectionStrings__redis"]);
        Assert.DoesNotContain(webEnvironment.Keys, key => key.StartsWith("MongoDb__", StringComparison.Ordinal));
        Assert.DoesNotContain(webEnvironment.Keys, key => key.StartsWith("NEXT_PUBLIC_", StringComparison.Ordinal));
        Assert.Equal("http://localhost:8080/realms/expense-tracker", apiEnvironment["Authentication__Issuer"]);
        Assert.Equal("{keycloak.bindings.http.url}/realms/expense-tracker/.well-known/openid-configuration",
            apiEnvironment["Authentication__MetadataAddress"]);
        Assert.Equal("expense-tracker-api", apiEnvironment["Authentication__Audience"]);
        Assert.Equal("expense-tracker-session-admin", apiEnvironment["KeycloakAdmin__ClientId"]);
        Assert.Equal("{keycloak.bindings.http.url}", apiEnvironment["KeycloakAdmin__BaseUrl"]);
        Assert.Equal("expense-tracker", apiEnvironment["KeycloakAdmin__Realm"]);
        Assert.Equal("{keycloak-session-admin-client-secret.value}", apiEnvironment["KeycloakAdmin__ClientSecret"]);
        Assert.DoesNotContain("OIDC_CLIENT_SECRET", apiEnvironment.Keys);
        Assert.DoesNotContain("REDIS_URL", apiEnvironment.Keys);
        Assert.DoesNotContain(apiEnvironment.Values, value => value.Contains("keycloak-web-client-secret", StringComparison.Ordinal));
        Assert.Equal("http://localhost:8080/realms/expense-tracker", webEnvironment["OIDC_ISSUER"]);
        Assert.Equal("{keycloak.bindings.http.url}/realms/expense-tracker/.well-known/openid-configuration",
            webEnvironment["OIDC_DISCOVERY_URL"]);
        Assert.Equal("expense-tracker-web", webEnvironment["OIDC_CLIENT_ID"]);
        Assert.Equal("{keycloak-web-client-secret.value}", webEnvironment["OIDC_CLIENT_SECRET"]);
        Assert.Equal("http://localhost:3000/auth/callback", webEnvironment["OIDC_REDIRECT_URI"]);
        Assert.Equal("http://localhost:3000", webEnvironment["APP_ORIGIN"]);
        Assert.Equal("{session-encryption-key.value}", webEnvironment["SESSION_ENCRYPTION_KEY"]);
        Assert.DoesNotContain("SESSION_ENCRYPTION_KEY", apiEnvironment.Keys);
        Assert.Contains("redis", webEnvironment["REDIS_URL"], StringComparison.Ordinal);
        Assert.StartsWith("{redis.bindings.tcp.scheme}://:", webEnvironment["REDIS_URL"], StringComparison.Ordinal);
        Assert.Contains(Resource(builder, "redis").Annotations.OfType<EndpointAnnotation>(), endpoint =>
            endpoint.Name == "tcp" && endpoint.UriScheme == "redis");
        Assert.Contains("{redis-password.value}", webEnvironment["REDIS_URL"], StringComparison.Ordinal);
        Assert.DoesNotContain(webEnvironment.Keys, key => key.StartsWith("KeycloakAdmin__", StringComparison.Ordinal));
        Assert.DoesNotContain(webEnvironment.Values, value => value.Contains("keycloak-session-admin-client-secret", StringComparison.Ordinal));
    }

    [Fact]
    public async Task IdentityResourcesPersistAndImportRealmWithPrivateCredentials()
    {
        await using var builder = await CreateBuilderAsync();
        var postgres = Resource(builder, "keycloak-postgres");
        var redis = Resource(builder, "redis");
        var keycloak = Resource(builder, "keycloak");
        Assert.IsType<PostgresServerResource>(postgres);
        Assert.IsType<PostgresDatabaseResource>(Resource(builder, "keycloak-db"));
        Assert.IsType<RedisResource>(redis);
        Assert.IsType<KeycloakResource>(keycloak);
        foreach (var resource in new[] { postgres, redis, keycloak })
        {
            Assert.NotEmpty(resource.Annotations.OfType<HealthCheckAnnotation>());
        }
        Assert.Contains(postgres.Annotations.OfType<ContainerMountAnnotation>(), mount =>
            mount.Type == ContainerMountType.Volume && mount.Source == "keycloak-postgres-data" &&
            mount.Target == "/var/lib/postgresql/data" && !mount.IsReadOnly);
        Assert.Contains(redis.Annotations.OfType<ContainerMountAnnotation>(), mount =>
            mount.Type == ContainerMountType.Volume && mount.Source == "redis-data" && mount.Target == "/data");
        Assert.Contains(keycloak.Annotations.OfType<ContainerMountAnnotation>(), mount =>
            mount.Type == ContainerMountType.BindMount && mount.Target == "/opt/keycloak/data/import" && mount.IsReadOnly &&
            mount.Source is not null && File.Exists(Path.Combine(mount.Source, "expense-tracker-realm.json")));
        Assert.Contains(keycloak.Annotations.OfType<EndpointAnnotation>(), endpoint =>
            endpoint.Name == "http" && endpoint.Port == 8080);
        Assert.Equal(new[] { ("keycloak-postgres", WaitType.WaitUntilHealthy) },
            keycloak.Annotations.OfType<WaitAnnotation>().Select(wait => (wait.Resource.Name, wait.WaitType)));
        var environment = await ReadEnvironmentAsync(keycloak);
        Assert.Equal("postgres", environment["KC_DB"]);
        Assert.Contains("keycloak-postgres", environment["KC_DB_URL_HOST"], StringComparison.Ordinal);
        Assert.Equal("keycloak", environment["KC_DB_URL_DATABASE"]);
        Assert.Equal("{keycloak-db-password.value}", environment["KC_DB_PASSWORD"]);
        Assert.Equal("{keycloak-db-username.value}", environment["KC_DB_USERNAME"]);
        Assert.Equal("{keycloak-admin-password.value}", environment["KC_BOOTSTRAP_ADMIN_PASSWORD"]);
        Assert.Equal("http://localhost:8080", environment["KC_HOSTNAME"]);
        Assert.Equal("true", environment["KC_HOSTNAME_BACKCHANNEL_DYNAMIC"]);
        Assert.Equal("{keycloak-web-client-secret.value}", environment["KEYCLOAK_WEB_CLIENT_SECRET"]);
        Assert.Equal("{keycloak-session-admin-client-secret.value}", environment["KEYCLOAK_SESSION_ADMIN_CLIENT_SECRET"]);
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

    [Theory]
    [InlineData(null, "false")]
    [InlineData("true", "true")]
    public async Task DemoDataRequiresPrivateExplicitOptInAndIsOnlyPassedToApi(string? flag, string expected)
    {
        await using var builder = await DistributedApplicationTestingBuilder.CreateAsync<Projects.ExpenseTracker_AppHost>(
            flag is null ? [] : [$"--DemoData:Enabled={flag}"]);
        var api = await ReadEnvironmentAsync(Resource(builder, "api"));
        var web = await ReadEnvironmentAsync(Resource(builder, "web"));
        Assert.Equal(expected, api.GetValueOrDefault("DemoData__Enabled"));
        Assert.DoesNotContain(web.Keys, key => key.Contains("DEMO", StringComparison.OrdinalIgnoreCase));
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
