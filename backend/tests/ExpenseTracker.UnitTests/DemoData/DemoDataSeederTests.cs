using ExpenseTracker.Application.Accounts;
using ExpenseTracker.Application.Categories;
using ExpenseTracker.Application.DemoData;
using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Ledger;
using ExpenseTracker.Application.Profiles;
using ExpenseTracker.Application.Transactions;
using ExpenseTracker.Testing;
using Xunit;

namespace ExpenseTracker.UnitTests.DemoData;

[Collection("Demo data telemetry isolation")]
public sealed class DemoDataSeederTests
{
    private static readonly UserIdentity Owner = new("issuer", "owner");

    [Fact]
    public async Task Bootstrap_waits_for_normal_onboarding_without_creating_ledger_or_changing_profile()
    {
        var f = new Fixture();
        await f.Seeder.EnsureSeededAsync(Owner, default);
        Assert.Null(await f.Profiles.FindAsync(Owner, default));
        var profile = await f.ProfileService.GetOrCreateAsync(Owner, default);
        await f.Seeder.EnsureSeededAsync(Owner, default);
        Assert.Null(profile.HomeCurrency);
        Assert.Null(profile.DisplayName);
        Assert.Equal(1, profile.Version);
        Assert.Equal(profile, await f.Profiles.FindAsync(Owner, default));
        Assert.Empty(await f.Accounts.ListAsync(Owner, true, default));
        Assert.DoesNotContain(await f.Categories.ListAsync(Owner, null, true, default), x => !x.IsSystem);
        Assert.Null(await f.Seeds.FindAsync(Owner, DemoDataSeeder.DataSetVersion, default));
    }

    [Fact]
    public async Task Complete_onboarding_preserves_chosen_currency_and_originals_even_when_normalization_fails()
    {
        var f = new Fixture();
        await f.ProfileService.UpdateAsync(Owner, new("Synthetic Owner", "EUR", 1), default);
        var accounts = await f.Accounts.ListAsync(Owner, true, default);
        Assert.Equal(5, accounts.Count);
        Assert.Equal("EUR", accounts.Single(x => x.Name == "DEMO - Synthetic home wallet").Currency.Value);
        var original = await f.Transactions.ListAsync(Owner, new(), null, 100, default);
        Assert.Equal(6, original.Count);
        Assert.All(original, x => Assert.Equal("Synthetic demo data; no real purchase.", x.Note));
        Assert.Contains(original, x => x.Currency.Value == "USD" && x.Amount.Value == 10m && x.OccurredOn == new DateOnly(2026, 10, 16));
        Assert.Contains(original, x => x.Currency.Value == "GBP" && x.Amount.Value == 3.25m);
        Assert.Equal("complete", (await f.Seeds.FindAsync(Owner, DemoDataSeeder.DataSetVersion, default))?.Status);
        await f.ProfileService.UpdateAsync(Owner, new("Synthetic Owner", "THB", 2), default);
        await f.ProfileService.GetOrCreateAsync(Owner, default);
        Assert.Equal(original, await f.Transactions.ListAsync(Owner, new(), null, 100, default));
        Assert.Equal(accounts, await f.Accounts.ListAsync(Owner, true, default));
        Assert.Equal("THB", (await f.Profiles.FindAsync(Owner, default))?.HomeCurrency?.Value);
    }

    [Fact]
    public async Task Owned_custom_category_alone_prevents_demo_resources()
    {
        var f = new Fixture();
        await f.CategoryService.CreateAsync(Owner, new("Personal category", "expense"), default);
        var before = await f.Categories.ListAsync(Owner, null, true, default);
        await f.ProfileService.UpdateAsync(Owner, new("Owner", "THB", 1), default);
        Assert.Empty(await f.Accounts.ListAsync(Owner, true, default));
        Assert.Empty(await f.Transactions.ListAsync(Owner, new(), null, 100, default));
        Assert.Equal(before, await f.Categories.ListAsync(Owner, null, true, default));
        Assert.Equal("skipped", (await f.Seeds.FindAsync(Owner, DemoDataSeeder.DataSetVersion, default))?.Status);
    }

    private sealed class Fixture
    {
        public InMemoryUserProfileRepository Profiles { get; } = new();
        public InMemoryFinancialAccountRepository Accounts { get; } = new();
        public InMemoryCategoryRepository Categories { get; } = new();
        public InMemoryTransactionRepository Transactions { get; }
        public SeedRepository Seeds { get; }
        public CategoryService CategoryService { get; }
        public UserProfileService ProfileService { get; }
        public DemoDataSeeder Seeder { get; }
        public Fixture()
        {
            var writes = new SerialTestWrites();
            Transactions = new(Accounts, Categories);
            Seeds = new(Accounts, Categories, Transactions);
            CategoryService = new(Categories, Transactions, TimeProvider.System, writes);
            Seeder = new(Profiles, Seeds, new(Accounts, TimeProvider.System, writes), CategoryService,
                new(Transactions, Accounts, Categories, writes, TimeProvider.System, new UnavailableNormalizationAccess()), writes);
            ProfileService = new(Profiles, TimeProvider.System, Seeder);
        }
    }
    // These serial application tests do not emulate Mongo transactions; rollback and concurrency
    // are verified against real MongoDB in DemoDataMongoTests.
    private sealed class SerialTestWrites : ILedgerWriteCoordinator
    {
        public Task<T> ExecuteAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken ct) => operation(ct);
    }
    private sealed class SeedRepository(IFinancialAccountRepository accounts, ICategoryRepository categories, ITransactionRepository transactions) : IDemoSeedRepository
    {
        private readonly Dictionary<(UserIdentity, string), DemoSeedState> markers = [];
        public Task<DemoSeedState?> FindAsync(UserIdentity owner, string version, CancellationToken ct) => Task.FromResult(markers.GetValueOrDefault((owner, version)));
        public async Task<bool> HasOwnedLedgerAsync(UserIdentity owner, CancellationToken ct) =>
            (await accounts.ListAsync(owner, true, ct)).Count > 0 || (await categories.ListAsync(owner, null, true, ct)).Any(x => !x.IsSystem)
            || (await transactions.ListAsync(owner, new(), null, 1, ct)).Count > 0;
        public Task InsertAsync(UserIdentity owner, DemoSeedState state, CancellationToken ct)
        { markers.Add((owner, state.DataSetVersion), state); return Task.CompletedTask; }
        public async Task<bool> CanResumeAsync(UserIdentity owner, DemoSeedState state, CancellationToken ct) =>
            (await accounts.ListAsync(owner, true, ct)).All(x => state.AccountIds.Contains(x.Id) && x.Version == 1 && !x.IsArchived)
            && (await categories.ListAsync(owner, null, true, ct)).Where(x => !x.IsSystem).All(x => state.CategoryIds.Contains(x.Id) && x.Version == 1 && !x.IsArchived);
        public Task FinishAsync(UserIdentity owner, string version, string status, CancellationToken ct)
        { markers[(owner, version)] = markers[(owner, version)] with { Status = status }; return Task.CompletedTask; }
    }
}

// Demo writes emit process-global normalization metrics observed by boundary tests.
[CollectionDefinition("Demo data telemetry isolation", DisableParallelization = true)]
public sealed class DemoDataTelemetryCollection;
