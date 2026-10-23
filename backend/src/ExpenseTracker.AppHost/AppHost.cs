using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;

var builder = DistributedApplication.CreateBuilder(args);

var mongoUser = builder.AddParameter("mongodb-username", secret: true);
var mongoPassword = builder.AddParameter("mongodb-password", secret: true);

var mongodb = builder.AddMongoDB("mongodb", userName: mongoUser, password: mongoPassword)
    .WithImageTag("8.2.12")
    .WithDataVolume("mongodb-data")
    .WithBindMount("../../../deploy/mongodb/ledger-entrypoint.sh", "/ledger-entrypoint.sh", isReadOnly: true)
    .WithEntrypoint("/bin/sh")
    .WithArgs("/ledger-entrypoint.sh");
var database = mongodb.AddDatabase("expense-tracker-db", "expense_tracker");

var keycloakDbUser = builder.AddParameter("keycloak-db-username", "keycloak");
var keycloakDbPassword = builder.AddParameter("keycloak-db-password", secret: true);
var keycloakAdminPassword = builder.AddParameter("keycloak-admin-password", secret: true);
var webClientSecret = builder.AddParameter("keycloak-web-client-secret", secret: true);
var sessionAdminSecret = builder.AddParameter("keycloak-session-admin-client-secret", secret: true);
var redisPassword = builder.AddParameter("redis-password", secret: true);
var sessionEncryptionKey = builder.AddParameter("session-encryption-key", secret: true);

var postgres = builder.AddPostgres("keycloak-postgres", keycloakDbUser, keycloakDbPassword)
    .WithImageTag("17.11-bookworm")
    .WithEnvironment("POSTGRES_DB", "keycloak")
    .WithDataVolume("keycloak-postgres-data");
var keycloakDatabase = postgres.AddDatabase("keycloak-db", "keycloak");
var redis = builder.AddRedis("redis", password: redisPassword)
    .WithImageTag("8.2.7-alpine")
    .WithDataVolume("redis-data")
    .WithArgs("--appendonly", "yes", "--appendfsync", "everysec");

// Keep the preview-only first-party Keycloak API localized to AppHost.
var keycloak = builder.AddKeycloak("keycloak", port: 8080, adminPassword: keycloakAdminPassword)
    .WithImageTag("26.6.3")
    .WithBindMount("../../../deploy/keycloak/realms", "/opt/keycloak/data/import", isReadOnly: true)
    .WithReferenceRelationship(keycloakDatabase.Resource)
    .WithEnvironment("KC_DB", "postgres")
    .WithEnvironment("KC_DB_URL_HOST", postgres.Resource.Host)
    .WithEnvironment("KC_DB_URL_PORT", postgres.Resource.Port)
    .WithEnvironment("KC_DB_URL_DATABASE", keycloakDatabase.Resource.DatabaseName)
    .WithEnvironment("KC_DB_USERNAME", keycloakDbUser)
    .WithEnvironment("KC_DB_PASSWORD", keycloakDbPassword)
    .WithEnvironment("KC_HOSTNAME", "http://localhost:8080")
    .WithEnvironment("KC_HOSTNAME_BACKCHANNEL_DYNAMIC", "true")
    .WithEnvironment("KC_METRICS_ENABLED", "true")
    .WithEnvironment("KEYCLOAK_WEB_CLIENT_SECRET", webClientSecret)
    .WithEnvironment("KEYCLOAK_SESSION_ADMIN_CLIENT_SECRET", sessionAdminSecret)
    .WaitFor(postgres);
var publicIssuer = "http://localhost:8080/realms/expense-tracker";
var discovery = ReferenceExpression.Create($"{keycloak.GetEndpoint("http")}/realms/expense-tracker/.well-known/openid-configuration");

#pragma warning disable ASPIREPROBES001
var api = builder.AddProject<Projects.ExpenseTracker_Api>("api")
    .WithEnvironment("OTEL_SERVICE_NAME", "expense-tracker-api")
    .WithEnvironment("DemoData__Enabled", builder.Configuration["DemoData:Enabled"] ?? "false")
    .WithHttpEndpoint(port: 5000, name: "http")
    .WithReferenceRelationship(database.Resource)
    .WithEnvironment("MongoDb__ConnectionString", ReferenceExpression.Create($"{database.Resource.ConnectionStringExpression}&replicaSet=rs0&directConnection=true"))
    .WithEnvironment("MongoDb__DatabaseName", database.Resource.DatabaseName)
    .WithReferenceRelationship(keycloak.Resource)
    .WithEnvironment("Authentication__Issuer", publicIssuer)
    .WithEnvironment("Authentication__MetadataAddress", discovery)
    .WithEnvironment("Authentication__Audience", "expense-tracker-api")
    .WithEnvironment("KeycloakAdmin__BaseUrl", keycloak.GetEndpoint("http"))
    .WithEnvironment("KeycloakAdmin__Realm", "expense-tracker")
    .WithEnvironment("KeycloakAdmin__ClientId", "expense-tracker-session-admin")
    .WithEnvironment("KeycloakAdmin__ClientSecret", sessionAdminSecret)
    .WithReference(redis)
    .WithHttpProbe(ProbeType.Liveness, "/alive")
    .WithHttpProbe(ProbeType.Readiness, "/health")
    .WaitFor(mongodb)
    .WaitFor(keycloak);
#pragma warning restore ASPIREPROBES001

#pragma warning disable ASPIREJAVASCRIPT001, ASPIREPROBES001
builder.AddJavaScriptApp("web", "../../../frontend", "dev")
    .WithNpm(installCommand: "ci")
    .WithHttpEndpoint(port: 3000, env: "PORT")
    .WithExternalHttpEndpoints()
    .WithOtlpExporter(OtlpProtocol.HttpJson)
    .WithEnvironment("OTEL_SERVICE_NAME", "expense-tracker-web")
    .WithReferenceRelationship(api.Resource)
    .WithEnvironment("API_BASE_URL", api.GetEndpoint("http"))
    .WithReferenceRelationship(keycloak.Resource)
    .WithReferenceRelationship(redis.Resource)
    .WithEnvironment("OIDC_ISSUER", publicIssuer)
    .WithEnvironment("OIDC_DISCOVERY_URL", discovery)
    .WithEnvironment("OIDC_CLIENT_ID", "expense-tracker-web")
    .WithEnvironment("OIDC_CLIENT_SECRET", webClientSecret)
    .WithEnvironment("OIDC_REDIRECT_URI", "http://localhost:3000/auth/callback")
    .WithEnvironment("APP_ORIGIN", "http://localhost:3000")
    .WithEnvironment("REDIS_URL", redis.Resource.UriExpression)
    .WithEnvironment("SESSION_ENCRYPTION_KEY", sessionEncryptionKey)
    .WithHttpProbe(ProbeType.Liveness, "/health/live")
    .WithHttpProbe(ProbeType.Readiness, "/health/ready")
    .WaitFor(api)
    .WaitFor(redis)
    .WaitFor(keycloak);
#pragma warning restore ASPIREJAVASCRIPT001, ASPIREPROBES001

builder.Build().Run();

public partial class Program
{
}
