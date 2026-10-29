using ExpenseTracker.Application.Categories;
using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Ledger;
using ExpenseTracker.Application.Organization;
using ExpenseTracker.Domain.Accounts;
using ExpenseTracker.Domain.Categories;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Money;
using ExpenseTracker.Domain.Organization;
using ExpenseTracker.Domain.Transactions;
using Xunit;

namespace ExpenseTracker.UnitTests.Organization;

public sealed class CategorizationServiceTests
{
    private static readonly UserIdentity Owner = new("issuer", "owner");
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-10-27T09:00:00Z");

    [Fact]
    public async Task Preview_is_bounded_read_only_and_returns_only_matching_owned_rows()
    {
        var fixture = await Fixture.Create();
        var draft = new CategorizationRuleDraft("Coffee", "merchant", "coffee", "expense", fixture.Food.Id, 10);

        var preview = await fixture.Service.PreviewAsync(Owner, draft, default);

        Assert.Equal(1, preview.TotalMatches);
        Assert.Single(preview.Sample);
        Assert.Equal(fixture.Coffee.Id, preview.Sample[0].TransactionId);
        Assert.Empty(fixture.Repository.Assignments);
    }

    [Fact]
    public async Task Explicit_apply_assigns_matches_once_and_replay_is_repeat_safe()
    {
        var fixture = await Fixture.Create();
        var rule = await fixture.Service.CreateAsync(Owner,
            new("Coffee", "merchant", "coffee", "expense", fixture.Food.Id, 10), default);

        var first = await fixture.Service.ApplyAsync(Owner, rule.Id, default);
        var second = await fixture.Service.ApplyAsync(Owner, rule.Id, default);

        Assert.Equal(1, first.AppliedCount);
        Assert.Equal(0, second.AppliedCount);
        Assert.Equal("rule", fixture.Repository.Transactions.Single(t => t.Id == fixture.Coffee.Id).CategoryAssignmentSource);
    }

    [Fact]
    public async Task Foreign_rule_and_category_are_not_visible()
    {
        var fixture = await Fixture.Create();
        await Assert.ThrowsAsync<LedgerNotFoundException>(() => fixture.Service.ApplyAsync(
            new UserIdentity("issuer", "other"), Guid.NewGuid(), default));
        await Assert.ThrowsAsync<LedgerNotFoundException>(() => fixture.Service.PreviewAsync(Owner,
            new("Foreign", "merchant", "coffee", "expense", Guid.NewGuid(), 1), default));
    }

    [Fact]
    public async Task Update_and_disable_require_current_version_and_preserve_owner()
    {
        var fixture = await Fixture.Create();
        var rule = await fixture.Service.CreateAsync(Owner,
            new("Coffee", "merchant", "coffee", "expense", fixture.Food.Id, 10), default);

        var updated = await fixture.Service.UpdateAsync(Owner, rule.Id,
            new("Cafe", "description", "latte", "expense", fixture.Food.Id, 2), 1, default);
        Assert.Equal("Cafe", updated.Name);
        Assert.Equal(2, updated.Version);
        await Assert.ThrowsAsync<LedgerConflictException>(() => fixture.Service.DisableAsync(Owner, rule.Id, 1, default));

        var disabled = await fixture.Service.DisableAsync(Owner, rule.Id, 2, default);
        Assert.False(disabled.IsEnabled);
        Assert.Equal(3, disabled.Version);
    }

    private sealed record Fixture(CategorizationService Service, FakeCategorizationRepository Repository,
        Category Food, FinancialTransaction Coffee)
    {
        public static async Task<Fixture> Create()
        {
            var key = OwnerKey.Create(Owner.Issuer, Owner.Subject);
            var categories = new FakeCategoryRepository();
            var food = Category.Create(key, "Food", "expense", Now);
            await categories.CreateAsync(Owner, food, default);
            var account = FinancialAccount.Create(key, "Wallet", "cash", CurrencyCode.Create("THB"), MoneyAmount.Create(0), Now);
            var coffee = FinancialTransaction.Create(key, account, SystemCategories.All.Single(c => c.Name == "Other expense"),
                "expense", MoneyAmount.Create(80), new(2026, 10, 27), "morning", Now, "Coffee House", "import");
            var groceries = FinancialTransaction.Create(key, account, food, "expense", MoneyAmount.Create(100),
                new(2026, 10, 27), null, Now, "Market", "manual");
            var repository = new FakeCategorizationRepository([coffee, groceries]);
            return new(new(repository, categories, new FixedTimeProvider(Now)), repository, food, coffee);
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class FakeCategoryRepository : ICategoryRepository
    {
        private readonly Dictionary<Guid, Category> items = SystemCategories.All.ToDictionary(x => x.Id);
        public Task<IReadOnlyList<Category>> ListAsync(UserIdentity owner, string? type, bool includeArchived, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<Category>>(items.Values.Where(x => x.IsSystem || x.OwnerKey == Key(owner)).ToArray());
        public Task<Category?> FindAsync(UserIdentity owner, Guid id, CancellationToken ct) => Task.FromResult(
            items.TryGetValue(id, out var item) && (item.IsSystem || item.OwnerKey == Key(owner)) ? item : null);
        public Task CreateAsync(UserIdentity owner, Category category, CancellationToken ct) { items.Add(category.Id, category); return Task.CompletedTask; }
        public Task<bool> TryUpdateAsync(UserIdentity owner, Category category, long expectedVersion, CancellationToken ct) => Task.FromResult(false);
        private static OwnerKey Key(UserIdentity owner) => OwnerKey.Create(owner.Issuer, owner.Subject);
    }

    private sealed class FakeCategorizationRepository(IEnumerable<FinancialTransaction> transactions) : ICategorizationRepository
    {
        private readonly Dictionary<Guid, CategorizationRule> rules = [];
        public List<FinancialTransaction> Transactions { get; } = [.. transactions];
        public List<Guid> Assignments { get; } = [];
        public Task<IReadOnlyList<CategorizationRule>> ListRulesAsync(UserIdentity owner, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<CategorizationRule>>(rules.Values.Where(x => x.OwnerKey == Key(owner)).ToArray());
        public Task<CategorizationRule?> FindRuleAsync(UserIdentity owner, Guid id, CancellationToken ct) => Task.FromResult(
            rules.TryGetValue(id, out var rule) && rule.OwnerKey == Key(owner) ? rule : null);
        public Task CreateRuleAsync(UserIdentity owner, CategorizationRule rule, CancellationToken ct) { rules.Add(rule.Id, rule); return Task.CompletedTask; }
        public Task<bool> TryUpdateRuleAsync(UserIdentity owner, CategorizationRule rule, long expectedVersion, CancellationToken ct)
        {
            if (!rules.TryGetValue(rule.Id, out var current) || current.OwnerKey != Key(owner) || current.Version != expectedVersion)
                return Task.FromResult(false);
            rules[rule.Id] = rule;
            return Task.FromResult(true);
        }
        public Task<IReadOnlyList<FinancialTransaction>> ListCandidatesAsync(UserIdentity owner, string transactionType, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<FinancialTransaction>>(Transactions.Where(x => x.OwnerKey == Key(owner) && x.TransactionType == transactionType).ToArray());
        public Task<bool> TryAssignAsync(UserIdentity owner, Guid transactionId, long expectedVersion, Category category,
            Guid ruleId, DateTimeOffset now, CancellationToken ct)
        {
            var index = Transactions.FindIndex(x => x.Id == transactionId && x.OwnerKey == Key(owner) && x.Version == expectedVersion);
            if (index < 0 || Transactions[index].AppliedRuleId == ruleId) return Task.FromResult(false);
            Transactions[index] = Transactions[index].AssignCategory(category, ruleId, expectedVersion, now);
            Assignments.Add(transactionId);
            return Task.FromResult(true);
        }
        private static OwnerKey Key(UserIdentity owner) => OwnerKey.Create(owner.Issuer, owner.Subject);
    }
}
