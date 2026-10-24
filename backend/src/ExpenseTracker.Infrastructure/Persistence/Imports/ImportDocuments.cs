using System.Text.Json;
using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Imports;
using ExpenseTracker.Infrastructure.Persistence.Ledger;
using MongoDB.Bson;
using MongoDB.Driver;

namespace ExpenseTracker.Infrastructure.Persistence.Imports;

// BSON documents use explicit lowercase fields; JSON payloads preserve immutable application records,
// exact decimal strings and DateOnly without depending on Mongo polymorphic serializers.
internal static class ImportDocuments
{
    internal static BsonDocument Owner(UserIdentity owner) => new() { { "issuer", owner.Issuer }, { "subject", owner.Subject } };
    internal static FilterDefinition<BsonDocument> Owned(UserIdentity owner) => Builders<BsonDocument>.Filter.Eq("owner.issuer", owner.Issuer) & Builders<BsonDocument>.Filter.Eq("owner.subject", owner.Subject);
    internal static FilterDefinition<BsonDocument> Id(UserIdentity owner, Guid id) => Owned(owner) & Builders<BsonDocument>.Filter.Eq("_id", id.ToString("D"));
    internal static string Encode<T>(T value) => JsonSerializer.Serialize(value);
    internal static T Decode<T>(BsonDocument document) => JsonSerializer.Deserialize<T>(document["payload"].AsString) ?? throw new InvalidOperationException("Invalid import storage state.");
    internal static BsonDocument Resource<T>(UserIdentity owner, Guid id, long version, T value) => new()
    { { "_id", id.ToString("D") }, { "owner", Owner(owner) }, { "version", version }, { "payload", Encode(value) } };
    internal static Task<BsonDocument?> Find(IMongoCollection<BsonDocument> collection, MongoLedgerSession session, FilterDefinition<BsonDocument> filter, CancellationToken ct) =>
        collection.FindLedger(session, filter).FirstOrDefaultAsync(ct)!;
    internal static ReplaceOptions ReplaceOptions => new() { Collation = Collation.Simple };
    internal static DeleteOptions DeleteOptions => new() { Collation = Collation.Simple };
}
