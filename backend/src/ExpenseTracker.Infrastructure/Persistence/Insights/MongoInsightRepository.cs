using System.Globalization;
using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Insights;
using ExpenseTracker.Infrastructure.Persistence.Ledger;
using ExpenseTracker.Infrastructure.Persistence.Profiles;
using MongoDB.Driver;

namespace ExpenseTracker.Infrastructure.Persistence.Insights;

public sealed class MongoInsightRepository(IMongoDatabase database) : IInsightRepository
{
    public async Task<InsightSourceData> ReadAsync(UserIdentity owner, DateOnly through, CancellationToken ct)
    {
        var ownerFilter = Builders<TransactionDocument>.Filter.Eq("owner.issuer", owner.Issuer) & Builders<TransactionDocument>.Filter.Eq("owner.subject", owner.Subject);
        var profile = await database.GetCollection<UserProfileDocument>("userProfiles").Find(
            Builders<UserProfileDocument>.Filter.Eq("_id.issuer", owner.Issuer) & Builders<UserProfileDocument>.Filter.Eq("_id.subject", owner.Subject)).FirstOrDefaultAsync(ct)
            ?? throw new InvalidOperationException("A profile is required for monthly insights.");
        if (profile.HomeCurrency is null) throw new InvalidOperationException("A home currency is required for monthly insights.");
        var transactions = await database.GetCollection<TransactionDocument>("transactions").Find(ownerFilter &
            Builders<TransactionDocument>.Filter.Eq(x => x.IsDeleted, false) &
            Builders<TransactionDocument>.Filter.Lte(x => x.OccurredOn, through.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))).Limit(5001).ToListAsync(ct);
        if (transactions.Count > 5000) throw new InvalidOperationException("Monthly insight history exceeds the supported limit.");
        var ids = transactions.Select(x => x.Id).ToArray();
        var snapshots = await database.GetCollection<TransactionNormalizationDocument>("transactionNormalizations").Find(
            Builders<TransactionNormalizationDocument>.Filter.Eq("owner.issuer", owner.Issuer) & Builders<TransactionNormalizationDocument>.Filter.Eq("owner.subject", owner.Subject) &
            Builders<TransactionNormalizationDocument>.Filter.In(x => x.TransactionId, ids)).ToListAsync(ct);
        var categories = await database.GetCollection<CategoryDocument>("categories").Find(
            Builders<CategoryDocument>.Filter.In(x => x.Id, transactions.Select(x => x.CategoryId).Distinct())).ToListAsync(ct);
        var normalByTransaction = snapshots.Where(x => x.TargetCurrency == profile.HomeCurrency)
            .GroupBy(x => x.TransactionId).ToDictionary(x => x.Key,
                x => x.OrderByDescending(s => s.TransactionVersion).ThenByDescending(s => s.CreatedAt).First());
        var categoryById = categories.ToDictionary(x => x.Id, x => x.Name);
        var rows = transactions.Select(x =>
        {
            normalByTransaction.TryGetValue(x.Id, out var snapshot);
            return new InsightTransaction(DateOnly.ParseExact(x.OccurredOn, "yyyy-MM-dd", CultureInfo.InvariantCulture),
                x.TransactionType, x.Amount.ToString(CultureInfo.InvariantCulture), x.Currency,
                snapshot is not null && (snapshot.TransactionVersion == x.Version
                    || (x.CategoryAssignmentSource == "rule" && snapshot.TransactionVersion == x.Version - 1))
                    ? snapshot.NormalizedAmount : null,
                profile.HomeCurrency, categoryById.GetValueOrDefault(x.CategoryId, "Uncategorized"), x.IsDeleted,
                Guid.Parse(x.AccountId));
        }).ToArray();
        var accounts = await database.GetCollection<FinancialAccountDocument>("accounts").Find(
            Builders<FinancialAccountDocument>.Filter.Eq("owner.issuer", owner.Issuer) & Builders<FinancialAccountDocument>.Filter.Eq("owner.subject", owner.Subject)).ToListAsync(ct);
        return new InsightSourceData(profile.HomeCurrency, rows, accounts.Select(x => new InsightAccount(
            x.OpeningBalance.ToString(CultureInfo.InvariantCulture), x.Status == "archived", x.Currency,
            Guid.Parse(x.Id))).ToArray());
    }
}
