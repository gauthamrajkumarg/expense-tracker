using ExpenseTracker.Application.Exports;
using ExpenseTracker.Application.Identity;
using MongoDB.Bson;
using MongoDB.Driver;

namespace ExpenseTracker.Infrastructure.Persistence.Exports;

public sealed class MongoUserDataExportReader(IMongoDatabase database) : IUserDataExportReader
{
    private static readonly string[] Collections = ["accounts", "categories", "transactions", "transactionNormalizations", "importSources", "importMappingProfiles", "importJobs", "categorizationRules", "monthlyBudgets"];
    public async Task<UserDataExport> ReadAsync(UserIdentity owner, CancellationToken ct)
    {
        var result = new Dictionary<string, IReadOnlyList<IReadOnlyDictionary<string, string?>>>(StringComparer.Ordinal);
        foreach (var name in Collections)
        {
            var collection = database.GetCollection<BsonDocument>(name);
            var owned = Builders<BsonDocument>.Filter.Eq("owner.issuer", owner.Issuer) & Builders<BsonDocument>.Filter.Eq("owner.subject", owner.Subject);
            var filter = name == "categories"
                ? owned | Builders<BsonDocument>.Filter.Eq("owner", BsonNull.Value)
                : owned;
            var rows = await collection.Find(filter).Limit(100_001).ToListAsync(ct);
            if (rows.Count > 100_000) throw new InvalidOperationException($"Export collection '{name}' exceeds the supported limit.");
            result[name] = rows.Select(row => (IReadOnlyDictionary<string, string?>)row.Elements
                .Where(x => x.Name is not "owner" and not "rawBytes" and not "base64")
                .ToDictionary(x => x.Name, x => x.Value.IsBsonNull ? null : x.Value.ToString(), StringComparer.Ordinal)).ToArray();
        }
        var profile = await database.GetCollection<BsonDocument>("userProfiles").Find(
            Builders<BsonDocument>.Filter.Eq("_id.issuer", owner.Issuer) & Builders<BsonDocument>.Filter.Eq("_id.subject", owner.Subject)).FirstOrDefaultAsync(ct);
        if (profile is not null) result["profile"] = [profile.Elements.Where(x => x.Name is not "_id").ToDictionary(x => x.Name, x => x.Value.IsBsonNull ? null : x.Value.ToString())];
        return new UserDataExport(profile?.GetValue("homeCurrency", BsonNull.Value).IsString == true ? profile["homeCurrency"].AsString : null, result);
    }
}
