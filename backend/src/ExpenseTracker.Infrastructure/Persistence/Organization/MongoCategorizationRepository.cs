using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Organization;
using ExpenseTracker.Domain.Categories;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Organization;
using ExpenseTracker.Domain.Transactions;
using ExpenseTracker.Infrastructure.Persistence.Ledger;
using MongoDB.Driver;

namespace ExpenseTracker.Infrastructure.Persistence.Organization;

public sealed class MongoCategorizationRepository(IMongoDatabase database, LedgerIndexes indexes) : ICategorizationRepository
{
    private readonly IMongoCollection<CategorizationRuleDocument> rules = database.GetCollection<CategorizationRuleDocument>("categorizationRules");
    private readonly IMongoCollection<TransactionDocument> transactions = database.GetCollection<TransactionDocument>("transactions");

    public async Task<IReadOnlyList<CategorizationRule>> ListRulesAsync(UserIdentity owner, CancellationToken ct)
    {
        await indexes.EnsureAsync(ct);
        var rows = await rules.Find(RuleOwnerFilter(owner), new FindOptions { Collation = Collation.Simple })
            .SortBy(x => x.Priority).ThenBy(x => x.CreatedAt).ToListAsync(ct);
        return rows.Select(x => x.ToDomain()).ToArray();
    }
    public async Task<CategorizationRule?> FindRuleAsync(UserIdentity owner, Guid id, CancellationToken ct)
    {
        await indexes.EnsureAsync(ct);
        var row = await rules.Find(RuleOwnerFilter(owner) & Builders<CategorizationRuleDocument>.Filter.Eq(x => x.Id, id.ToString("D")), new FindOptions { Collation = Collation.Simple }).FirstOrDefaultAsync(ct);
        return row?.ToDomain();
    }
    public async Task CreateRuleAsync(UserIdentity owner, CategorizationRule rule, CancellationToken ct)
    {
        EnsureOwner(owner, rule); await indexes.EnsureAsync(ct);
        try { await rules.InsertOneAsync(CategorizationRuleDocument.FromDomain(rule), cancellationToken: ct); }
        catch (MongoWriteException error) when (error.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        { throw new LedgerConflictException("A categorization rule with these values already exists."); }
    }
    public async Task<bool> TryUpdateRuleAsync(UserIdentity owner, CategorizationRule rule, long expectedVersion, CancellationToken ct)
    {
        EnsureOwner(owner, rule); await indexes.EnsureAsync(ct);
        var result = await rules.ReplaceOneAsync(RuleOwnerFilter(owner) & Builders<CategorizationRuleDocument>.Filter.Eq(x => x.Id, rule.Id.ToString("D")) & Builders<CategorizationRuleDocument>.Filter.Eq(x => x.Version, expectedVersion), CategorizationRuleDocument.FromDomain(rule), new ReplaceOptions { Collation = Collation.Simple }, ct);
        return result.MatchedCount == 1;
    }
    public async Task<IReadOnlyList<FinancialTransaction>> ListCandidatesAsync(UserIdentity owner, string type, CancellationToken ct)
    {
        await indexes.EnsureAsync(ct);
        var filter = MongoTransactionRepository.OwnerFilter(owner) & Builders<TransactionDocument>.Filter.Eq(x => x.IsDeleted, false) & Builders<TransactionDocument>.Filter.Eq(x => x.TransactionType, type);
        var rows = await transactions.Find(filter, new FindOptions { Collation = Collation.Simple }).Limit(5001).ToListAsync(ct);
        if (rows.Count > 5000) throw new InvalidOperationException("Categorization candidate set exceeds the supported limit.");
        return rows.Select(x => x.ToDomain()).ToArray();
    }
    public async Task<bool> TryAssignAsync(UserIdentity owner, Guid id, long version, Category category, Guid ruleId, DateTimeOffset now, CancellationToken ct)
    {
        var update = Builders<TransactionDocument>.Update.Set(x => x.CategoryId, category.Id.ToString("D"))
            .Set(x => x.CategoryAssignmentSource, "rule").Set(x => x.AppliedRuleId, ruleId.ToString("D"))
            .Set(x => x.UpdatedAt, now.UtcDateTime).Inc(x => x.Version, 1);
        var result = await transactions.UpdateOneAsync(AssignmentFilter(owner, id, version), update, new UpdateOptions { Collation = Collation.Simple }, ct);
        return result.ModifiedCount == 1;
    }
    internal static FilterDefinition<CategorizationRuleDocument> RuleOwnerFilter(UserIdentity owner) =>
        Builders<CategorizationRuleDocument>.Filter.Eq("owner.issuer", owner.Issuer) & Builders<CategorizationRuleDocument>.Filter.Eq("owner.subject", owner.Subject);
    internal static FilterDefinition<TransactionDocument> AssignmentFilter(UserIdentity owner, Guid id, long version) =>
        MongoTransactionRepository.UpdateFilter(owner, id, version);
    private static void EnsureOwner(UserIdentity owner, CategorizationRule rule)
    { if (rule.OwnerKey != OwnerKey.Create(owner.Issuer, owner.Subject)) throw new InvalidOperationException("Rule owner mismatch."); }
}
