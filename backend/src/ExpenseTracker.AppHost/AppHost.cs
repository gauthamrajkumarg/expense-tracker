using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;

var builder = DistributedApplication.CreateBuilder(args);

var mongoUser = builder.AddParameter("mongodb-username", secret: true);
var mongoPassword = builder.AddParameter("mongodb-password", secret: true);

var mongodb = builder.AddMongoDB("mongodb", userName: mongoUser, password: mongoPassword)
    .WithDataVolume("mongodb-data");
var database = mongodb.AddDatabase("expense-tracker-db", "expense_tracker");

#pragma warning disable ASPIREPROBES001
var api = builder.AddProject<Projects.ExpenseTracker_Api>("api")
    .WithEnvironment("OTEL_SERVICE_NAME", "expense-tracker-api")
    .WithHttpEndpoint(port: 5000, name: "http")
    .WithReferenceRelationship(database.Resource)
    .WithEnvironment("MongoDb__ConnectionString", database.Resource.ConnectionStringExpression)
    .WithEnvironment("MongoDb__DatabaseName", database.Resource.DatabaseName)
    .WithHttpProbe(ProbeType.Liveness, "/alive")
    .WithHttpProbe(ProbeType.Readiness, "/health")
    .WaitFor(mongodb);
#pragma warning restore ASPIREPROBES001

#pragma warning disable ASPIREJAVASCRIPT001
builder.AddJavaScriptApp("web", "../../../frontend", "dev")
    .WithNpm(installCommand: "ci")
    .WithHttpEndpoint(port: 3000, env: "PORT")
    .WithExternalHttpEndpoints()
    .WithOtlpExporter(OtlpProtocol.HttpJson)
    .WithEnvironment("OTEL_SERVICE_NAME", "expense-tracker-web")
    .WithReferenceRelationship(api.Resource)
    .WithEnvironment("API_BASE_URL", api.GetEndpoint("http"))
    .WithHttpHealthCheck("/")
    .WaitFor(api);
#pragma warning restore ASPIREJAVASCRIPT001

builder.Build().Run();

public partial class Program
{
}
