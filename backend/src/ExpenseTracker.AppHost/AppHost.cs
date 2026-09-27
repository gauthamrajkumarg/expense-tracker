using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;

var builder = DistributedApplication.CreateBuilder(args);

var mongoUser = builder.AddParameter("mongodb-username", secret: true);
var mongoPassword = builder.AddParameter("mongodb-password", secret: true);

var mongodb = builder.AddMongoDB("mongodb", userName: mongoUser, password: mongoPassword)
    .WithDataVolume("mongodb-data");
var database = mongodb.AddDatabase("expense-tracker-db", "expense_tracker");

var api = builder.AddProject<Projects.ExpenseTracker_Api>("api")
    .WithHttpEndpoint(port: 5000, name: "http")
    .WithReferenceRelationship(database.Resource)
    .WithEnvironment("MongoDb__ConnectionString", database.Resource.ConnectionStringExpression)
    .WithEnvironment("MongoDb__DatabaseName", database.Resource.DatabaseName)
#pragma warning disable ASPIREPROBES001
    .WithHttpProbe(ProbeType.Liveness, "/alive")
    .WithHttpProbe(ProbeType.Readiness, "/health")
#pragma warning restore ASPIREPROBES001
    .WaitFor(mongodb);

#pragma warning disable ASPIREJAVASCRIPT001
builder.AddJavaScriptApp("web", "../../../frontend", "dev")
    .WithNpm(installCommand: "ci")
    .WithHttpEndpoint(port: 3000, env: "PORT")
    .WithExternalHttpEndpoints()
    .WithOtlpExporter(OtlpProtocol.HttpJson)
    .WithReferenceRelationship(api.Resource)
    .WithEnvironment("API_BASE_URL", api.GetEndpoint("http"))
    .WithHttpHealthCheck("/")
    .WaitFor(api);
#pragma warning restore ASPIREJAVASCRIPT001

builder.Build().Run();

public partial class Program
{
}
