using ExpenseTracker.Application.Exports;
using ExpenseTracker.Application.Identity;
using MongoDB.Bson;
using MongoDB.Driver;

namespace ExpenseTracker.Infrastructure.Persistence.Exports;

public sealed class MongoUserDataExportReader(IMongoDatabase database) : IUserDataExportReader
{
    private static readonly string[] Collections = ["accounts", "categories", "transactions", "transactionNormalizations", "importSources", "importProfiles", "importJobs", "categorizationRules", "monthlyBudgets"];
    public async Task<UserDataExport> ReadAsync(UserIdentity owner, CancellationToken ct)
    {
        var result = new Dictionary<string, IReadOnlyList<IReadOnlyDictionary<string, string?>>>(StringComparer.Ordinal);
        foreach (var name in Collections)
        {
            var collection = database.GetCollection<BsonDocument>(name);
            var filter = Builders<BsonDocument>.Filter.Eq("owner.issuer", owner.Issuer) & Builders<BsonDocument>.Filter.Eq("owner.subject", owner.Subject);
            var rows = await collection.Find(filter).Limit(100_000).ToListAsync(ct);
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
