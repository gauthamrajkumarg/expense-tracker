using System.Text;
using ExpenseTracker.Application.Accounts;
using ExpenseTracker.Application.Categories;
using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Imports;
using ExpenseTracker.Domain.Imports;
using ExpenseTracker.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MongoDB.Driver;

// Synthetic, isolated process harness. Never point it at an existing/shared database.
try
{
    if (args.Length != 5 || args[0] is not ("first" or "recover") || !args[2].StartsWith("task4_restart_", StringComparison.Ordinal)) return 2;
    var mode = args[0]; var port = int.Parse(args[1]); var name = args[2]; var marker = args[3]; var summary = args[4];
    var direct = new MongoClient($"mongodb://127.0.0.1:{port}/?directConnection=true&serverSelectionTimeoutMS=2000");
    if (mode == "first")
    {
        await direct.GetDatabase("admin").RunCommandAsync<BsonDocument>(new BsonDocument("replSetInitiate", new BsonDocument
        { { "_id", "task4restart" }, { "members", new BsonArray { new BsonDocument { { "_id", 0 }, { "host", $"127.0.0.1:{port}" } } } } }));
        for (var i = 0; i < 50; i++)
        {
            if ((await direct.GetDatabase("admin").RunCommandAsync<BsonDocument>(new BsonDocument("hello", 1))).GetValue("isWritablePrimary", false).AsBoolean) break;
            await Task.Delay(200);
        }
    }
    var connection = $"mongodb://127.0.0.1:{port}/?replicaSet=task4restart&serverSelectionTimeoutMS=2000";
    var builder = Host.CreateApplicationBuilder(); builder.Logging.ClearProviders();
    builder.Configuration["MongoDb:ConnectionString"] = connection; builder.Configuration["MongoDb:DatabaseName"] = name;
    // Validation dependencies are unused by the probe, but AddInfrastructure validates its complete composition.
    builder.Configuration["KeycloakAdmin:BaseUrl"] = "https://identity.example.test";
    builder.Configuration["KeycloakAdmin:Realm"] = "test"; builder.Configuration["Authentication:Issuer"] = "https://identity.example.test/realms/test";
    builder.Configuration["KeycloakAdmin:ClientId"] = "synthetic"; builder.Configuration["KeycloakAdmin:ClientSecret"] = "synthetic";
    builder.Configuration["ConnectionStrings:redis"] = "localhost:6379";
    builder.Services.AddInfrastructure(builder.Configuration);
    if (mode == "first") builder.Services.AddScoped<IImportRowCommitter>(services => new PausedCommitter(ActivatorUtilities.CreateInstance<ImportRowCommitter>(services), marker));
    using var host = builder.Build(); var owner = new UserIdentity("synthetic", "restart");
    var database = host.Services.GetRequiredService<IMongoDatabase>();
    if (mode == "first")
    {
        using var scope = host.Services.CreateScope(); var services = scope.ServiceProvider;
        var account = await services.GetRequiredService<FinancialAccountService>().CreateAsync(owner, new("Synthetic", "cash", "THB", "0"), default);
        var source = await services.GetRequiredService<ImportSourceService>().SaveSourceAsync(owner, new(Guid.NewGuid(), account.Id, "Synthetic"), default);
        var csv = "date,amount\n" + string.Join('\n', Enumerable.Range(1, 60).Select(i => $"2026-10-01,-{i}")) + "\n";
        var preparation = services.GetRequiredService<IImportPreparationAccess>();
        var draft = await preparation.CreateUploadAsync(owner, new(Guid.NewGuid(), source.Id, account.Id, "synthetic.csv", Convert.ToBase64String(Encoding.UTF8.GetBytes(csv))), default);
        await preparation.PreviewAsync(owner, draft.Id, new(1, new(0, "yyyy-MM-dd", ImportNumberConvention.InvariantDecimal, ImportAmountMode.SignedPositiveIncome, AmountColumn: 1), SystemCategories.All.First(c => c.Type == "income").Id, SystemCategories.All.First(c => c.Type == "expense").Id), default);
        await services.GetRequiredService<ImportJobService>().ConfirmAsync(owner, draft.Id, new(Guid.NewGuid(), 2), default);
    }
    await host.StartAsync();
    if (mode == "first")
    {
        for (var i = 0; i < 200 && !File.Exists(marker); i++) await Task.Delay(50);
        if (!File.Exists(marker)) return 3;
        var before = await database.GetCollection<BsonDocument>("importJobs").Find(FilterDefinition<BsonDocument>.Empty).SingleAsync();
        await Task.Delay(TimeSpan.FromSeconds(21)); // Prove the default 20-second server lease renewal, without changing production timings.
        var after = await database.GetCollection<BsonDocument>("importJobs").Find(FilterDefinition<BsonDocument>.Empty).SingleAsync();
        if (after["leaseExpiresAt"].ToUniversalTime() <= before["leaseExpiresAt"].ToUniversalTime() || after["accepted"].AsInt32 != 1 || after["pending"].AsInt32 != 59) return 4;
        File.WriteAllText(summary, "accepted=1 pending=59 total=60 renewal=passed");
        await Task.Delay(Timeout.Infinite); // The orchestrating script kills this actual worker process here.
    }
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(100));
    while (true)
    {
        var doc = await database.GetCollection<BsonDocument>("importJobs").Find(FilterDefinition<BsonDocument>.Empty).SingleAsync(timeout.Token);
        if (doc["state"].AsString == "completed")
        {
            foreach (var collection in new[] { "transactions", "transactionCreateReceipts", "importClaims", "importResults" })
                if (await database.GetCollection<BsonDocument>(collection).CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty, cancellationToken: timeout.Token) != 60) return 5;
            if (await database.GetCollection<BsonDocument>("importJobRows").CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty, cancellationToken: timeout.Token) != 0) return 6;
            if (doc["total"].AsInt32 != 60 || doc["accepted"].AsInt32 != 60 || doc["pending"].AsInt32 != 0 || doc["duplicate"].AsInt32 != 0 || doc["rejected"].AsInt32 != 0 || doc["correctedAccepted"].AsInt32 != 0) return 7;
            File.WriteAllText(summary, "state=completed total=60 pending=0 accepted=60 duplicate=0 rejected=0 correctedAccepted=0 originals=60 receipts=60 claims=60 results=60 remainingRows=0");
            await host.StopAsync(); return 0;
        }
        await Task.Delay(100, timeout.Token);
    }
}
catch (Exception) { Console.Error.WriteLine("Synthetic restart probe failed."); return 1; }

sealed class PausedCommitter(IImportRowCommitter inner, string marker) : IImportRowCommitter
{
    public async Task<ImportRowCommitResult> CommitAsync(ImportJobLease lease, int rowNumber, CancellationToken ct)
    {
        var result = await inner.CommitAsync(lease, rowNumber, ct);
        File.WriteAllText(marker, "committed");
        await Task.Delay(Timeout.Infinite, ct);
        return result;
    }
}
