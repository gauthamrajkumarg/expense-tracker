using ExpenseTracker.Application.Ledger;
using ExpenseTracker.Application.ExchangeRates;
using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Transactions;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Money;
using ExpenseTracker.Domain.Profiles;
using ExpenseTracker.Domain.Transactions;
using ExpenseTracker.Testing;
using Xunit;

namespace ExpenseTracker.UnitTests.Ledger;

public sealed class TransactionNormalizationServiceTests
{
    private static readonly UserIdentity Owner = new("issuer", "owner");
    private static readonly DateOnly Date = new(2026, 10, 16);

    [Fact]
    public async Task Conversion_preserves_original_and_replay_returns_same_snapshot()
    {
        var f = await Fixture.Create(); var operation = Guid.NewGuid();
        var first = await f.Service.NormalizeAsync(Owner, f.Transaction.Id, operation, default);
        var replay = await f.Service.NormalizeAsync(Owner, f.Transaction.Id, operation, default);
        Assert.Equal("352.50", first.NormalizedAmount); Assert.Equal("10", first.OriginalAmount);
        Assert.Equal("35.25", first.Rate); Assert.Equal("direct", first.Derivation);
        Assert.Equal(first, replay); Assert.Single(f.Snapshots.Items);
        Assert.Equal(f.Transaction, await f.Transactions.FindAsync(Owner, f.Transaction.Id, default));
    }

    [Fact]
    public async Task Same_currency_never_calls_provider_or_cache()
    {
        var f = await Fixture.Create("USD"); f.Provider.Fail = true; f.Cache.Fail = true;
        var result = await f.Service.NormalizeAsync(Owner, f.Transaction.Id, Guid.NewGuid(), default);
        Assert.Equal("same_currency", result.Status); Assert.Equal("1", result.Rate); Assert.Equal("10.00", result.NormalizedAmount);
    }

    [Theory]
    [InlineData(HistoricalRateStatus.Stale, "stale", "35.25")]
    [InlineData(HistoricalRateStatus.Unavailable, "unavailable", null)]
    public async Task Missing_or_stale_rates_have_no_invented_conversion(HistoricalRateStatus status, string expected, string? rate)
    {
        var f = await Fixture.Create(); f.Provider.Status = status;
        var result = await f.Service.NormalizeAsync(Owner, f.Transaction.Id, Guid.NewGuid(), default);
        Assert.Equal(expected, result.Status); Assert.Null(result.NormalizedAmount); Assert.Equal(rate, result.Rate);
        Assert.Single(f.Snapshots.Items);
    }

    [Fact]
    public async Task Cache_hit_survives_provider_failure_and_dataset_change_misses()
    {
        var f = await Fixture.Create();
        await f.Service.NormalizeAsync(Owner, f.Transaction.Id, Guid.NewGuid(), default);
        f.Provider.Fail = true;
        Assert.Equal("available", (await f.Service.NormalizeAsync(Owner, f.Transaction.Id, Guid.NewGuid(), default)).Status);
        f.Provider.Version = "v2";
        var result = await f.Service.NormalizeAsync(Owner, f.Transaction.Id, Guid.NewGuid(), default);
        Assert.Equal("unavailable", result.Status); Assert.Equal("provider_failure", result.Reason);
        Assert.Null(result.Rate); Assert.Equal("10", result.OriginalAmount);
    }

    [Fact]
    public async Task Profile_change_keeps_old_basis_visible_until_new_operation()
    {
        var f = await Fixture.Create(); var operation = Guid.NewGuid();
        var old = await f.Service.NormalizeAsync(Owner, f.Transaction.Id, operation, default);
        await f.Home("EUR");
        var current = await f.Service.GetCurrentAsync(Owner, f.Transaction.Id, default);
        Assert.Equal(old, current?.Snapshot); Assert.True(current?.BasisChanged);
        Assert.Equal(old, await f.Service.NormalizeAsync(Owner, f.Transaction.Id, operation, default));
        var updated = await f.Service.NormalizeAsync(Owner, f.Transaction.Id, Guid.NewGuid(), default);
        Assert.Equal("EUR", updated.TargetCurrency); Assert.Equal(2, f.Snapshots.Items.Count);
    }

    [Fact]
    public async Task Edit_during_provider_lookup_does_not_persist_wrong_version()
    {
        var f = await Fixture.Create(); f.Provider.BeforeResult = f.Edit;
        await Assert.ThrowsAsync<LedgerConflictException>(() => f.Service.NormalizeAsync(Owner, f.Transaction.Id, Guid.NewGuid(), default));
        Assert.Empty(f.Snapshots.Items); Assert.Null(await f.Service.GetCurrentAsync(Owner, f.Transaction.Id, default));
    }

    [Fact]
    public async Task Edit_after_preappend_check_never_exposes_old_snapshot_as_current()
    {
        var f = await Fixture.Create(); f.Snapshots.AfterAppend = f.Edit;
        await Assert.ThrowsAsync<LedgerConflictException>(() => f.Service.NormalizeAsync(Owner, f.Transaction.Id, Guid.NewGuid(), default));
        Assert.Single(f.Snapshots.Items); Assert.Null(await f.Service.GetCurrentAsync(Owner, f.Transaction.Id, default));
    }

    [Fact]
    public async Task Owner_and_invalid_input_fail_without_any_snapshot_or_operation_write()
    {
        var f = await Fixture.Create();
        foreach (var other in new[] { new UserIdentity("ISSUER", "owner"), new UserIdentity("issuer", "OWNER") })
            await Assert.ThrowsAsync<LedgerNotFoundException>(() => f.Service.NormalizeAsync(other, f.Transaction.Id, Guid.NewGuid(), default));
        await Assert.ThrowsAsync<DomainValidationException>(() => f.Service.NormalizeAsync(Owner, f.Transaction.Id, Guid.Empty, default));
        await Assert.ThrowsAsync<DomainValidationException>(() => f.Service.RecalculatePageAsync(Owner, Guid.NewGuid(), null, 101, default));
        await Assert.ThrowsAsync<DomainValidationException>(() => f.Service.RecalculatePageAsync(Owner, Guid.NewGuid(), "bad", 1, default));
        Assert.Empty(f.Snapshots.Items); Assert.Empty(f.Snapshots.Operations);
    }

    [Fact]
    public async Task Cancellation_keeps_successful_snapshots_and_can_resume_same_page()
    {
        var f = await Fixture.Create(); await f.AddTransaction(); var operation = Guid.NewGuid();
        using var source = new CancellationTokenSource();
        f.Snapshots.AfterAppend = () => { source.Cancel(); return Task.CompletedTask; };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => f.Service.RecalculatePageAsync(Owner, operation, null, 2, source.Token));
        Assert.Single(f.Snapshots.Items); f.Snapshots.AfterAppend = null;
        var resumed = await f.Service.RecalculatePageAsync(Owner, operation, null, 2, default);
        Assert.Equal(2, resumed.Available); Assert.Equal(2, f.Snapshots.Items.Count); Assert.Null(resumed.ContinuationCursor);
    }

    [Fact]
    public async Task Bounded_pages_pin_target_across_profile_changes_and_validate_cursor_ownership()
    {
        var f = await Fixture.Create(); await f.AddTransaction(); var operation = Guid.NewGuid();
        var first = await f.Service.RecalculatePageAsync(Owner, operation, null, 1, default);
        Assert.Equal(1, first.Available); Assert.NotNull(first.ContinuationCursor);
        await f.Home("EUR");
        await Assert.ThrowsAsync<DomainValidationException>(() => f.Service.RecalculatePageAsync(Owner, Guid.NewGuid(), first.ContinuationCursor, 1, default));
        await Assert.ThrowsAsync<DomainValidationException>(() => f.Service.RecalculatePageAsync(new("issuer", "other"), operation, first.ContinuationCursor, 1, default));
        var second = await f.Service.RecalculatePageAsync(Owner, operation, first.ContinuationCursor, 1, default);
        Assert.Equal(1, second.Available); Assert.Null(second.ContinuationCursor);
        Assert.All(f.Snapshots.Items, x => Assert.Equal("THB", x.TargetCurrency));
        var replay = await f.Service.RecalculatePageAsync(Owner, operation, null, 1, default);
        Assert.Equal(first.ContinuationCursor, replay.ContinuationCursor); Assert.Equal(2, f.Snapshots.Items.Count);
    }

    [Fact]
    public async Task Invalid_provider_pair_and_overflow_leave_no_snapshot()
    {
        var f = await Fixture.Create(); f.Provider.WrongPair = true;
        await Assert.ThrowsAsync<DomainValidationException>(() => f.Service.NormalizeAsync(Owner, f.Transaction.Id, Guid.NewGuid(), default));
        Assert.Empty(f.Snapshots.Items);
        f.Provider.WrongPair = false; f.Provider.Rate = "999999999999999999999999999999";
        await Assert.ThrowsAsync<DomainValidationException>(() => f.Service.NormalizeAsync(Owner, f.Transaction.Id, Guid.NewGuid(), default));
        Assert.Empty(f.Snapshots.Items);
    }

    [Fact]
    public async Task Partial_batch_failure_retries_without_mutating_prior_success()
    {
        var f = await Fixture.Create(); await f.AddTransaction(); var operation = Guid.NewGuid();
        var calls = 0;
        f.Provider.BeforeResult = () => { if (++calls == 1) throw new DomainValidationException("rate", "Invalid fixture"); return Task.CompletedTask; };
        var first = await f.Service.RecalculatePageAsync(Owner, operation, null, 2, default);
        Assert.Equal(1, first.Available); Assert.Equal(1, first.Failed);
        var saved = Assert.Single(f.Snapshots.Items);
        f.Provider.BeforeResult = null;
        var retry = await f.Service.RecalculatePageAsync(Owner, operation, null, 2, default);
        Assert.Equal(2, retry.Available); Assert.Equal(0, retry.Failed);
        Assert.Equal(2, f.Snapshots.Items.Count); Assert.Contains(saved, f.Snapshots.Items);
    }

    [Fact]
    public async Task Telemetry_contains_only_bounded_classifications_and_durations()
    {
        var activities = new List<System.Diagnostics.Activity>();
        var measurements = new List<(double Value, KeyValuePair<string, object?>[] Tags)>();
        using var listener = new System.Diagnostics.ActivityListener
        {
            ShouldListenTo = source => source.Name == "ExpenseTracker.Normalization",
            Sample = (ref System.Diagnostics.ActivityCreationOptions<System.Diagnostics.ActivityContext> _) => System.Diagnostics.ActivitySamplingResult.AllData,
            ActivityStopped = activity => activities.Add(activity)
        };
        System.Diagnostics.ActivitySource.AddActivityListener(listener);
        using var meter = new System.Diagnostics.Metrics.MeterListener();
        meter.InstrumentPublished = (instrument, consumer) => { if (instrument.Meter.Name == "ExpenseTracker.Normalization") consumer.EnableMeasurementEvents(instrument); };
        meter.SetMeasurementEventCallback<double>((_, value, tags, _) => measurements.Add((value, tags.ToArray())));
        meter.Start();
        var f = await Fixture.Create();
        await f.Service.NormalizeAsync(Owner, f.Transaction.Id, Guid.NewGuid(), default);
        await f.Service.NormalizeAsync(Owner, f.Transaction.Id, Guid.NewGuid(), default);
        f.Provider.Name = "PRIVATE PROVIDER BODY"; f.Provider.Fail = true;
        var unavailable = await f.Service.NormalizeAsync(Owner, f.Transaction.Id, Guid.NewGuid(), default);
        Assert.Equal("provider_failure", unavailable.Reason);
        Assert.Equal(3, activities.Count); Assert.Equal(3, measurements.Count);
        Assert.Contains(activities, a => a.GetTagItem("cache") as string == "hit");
        Assert.Contains(activities, a => a.GetTagItem("provider") as string == "other" && a.GetTagItem("outcome") as string == "unavailable");
        foreach (var tags in activities.Select(a => a.TagObjects.ToArray()).Concat(measurements.Select(m => m.Tags)))
        {
            Assert.Equal(new[] { "cache", "classification", "outcome", "provider" }, tags.Select(t => t.Key).Order().ToArray());
            Assert.All(tags, tag => Assert.Contains(tag.Value as string, new[] { "miss", "hit", "bypass", "replay", "same_currency", "cross_currency", "available", "unavailable", "stale", "failed", "canceled", "deterministic-fixture", "not-configured", "same-currency", "other" }));
        }
        Assert.All(activities, a => { Assert.Empty(a.Events); Assert.Null(a.StatusDescription); });
        Assert.All(measurements, m => Assert.True(double.IsFinite(m.Value) && m.Value >= 0));
    }

    private sealed class TestProvider : IHistoricalExchangeRateProvider
    {
        public string Name = "deterministic-fixture";
        public string Provider => Name;
        public string Version = "v1";
        public string DataSetVersion => Version;
        public bool Fail, WrongPair;
        public string Rate = "35.25";
        public HistoricalRateStatus Status = HistoricalRateStatus.Available;
        public Func<Task>? BeforeResult;
        public async Task<HistoricalRateResult> GetAsync(HistoricalRateRequest request, CancellationToken ct)
        {
            if (BeforeResult is not null) await BeforeResult();
            ct.ThrowIfCancellationRequested();
            if (Fail) throw new InvalidOperationException("PRIVATE RAW RESPONSE");
            return new(Status, Status == HistoricalRateStatus.Unavailable ? null : Rate, Provider, DataSetVersion,
                request.EffectiveDate, null, DateTimeOffset.UtcNow, Status == HistoricalRateStatus.Available ? null : "missing_date",
                WrongPair ? "EUR" : request.SourceCurrency, request.TargetCurrency, "direct");
        }
    }
    private sealed class Cache : IExchangeRateCache
    {
        private readonly Dictionary<HistoricalRateCacheKey, HistoricalRateCacheEntry> entries = [];
        public bool Fail;
        public Task<HistoricalRateCacheEntry?> FindAsync(HistoricalRateCacheKey key, CancellationToken ct) =>
            Fail ? throw new InvalidOperationException() : Task.FromResult(entries.GetValueOrDefault(key));
        public Task StoreAsync(HistoricalRateCacheEntry entry, CancellationToken ct)
        { if (Fail) throw new InvalidOperationException(); entries[entry.Key] = entry; return Task.CompletedTask; }
    }
    private sealed class Fixture
    {
        public InMemoryFinancialAccountRepository Accounts = new();
        public InMemoryCategoryRepository Categories = new();
        public InMemoryUserProfileRepository Profiles = new();
        public InMemoryTransactionRepository Transactions = null!;
        public InMemoryTransactionNormalizationRepository Snapshots = null!;
        public TestProvider Provider = new(); public Cache Cache = new();
        public FinancialTransaction Transaction = null!;
        public TransactionNormalizationService Service => new(Transactions, Profiles, Snapshots, Provider, Cache, TimeProvider.System);
        public static async Task<Fixture> Create(string home = "THB")
        {
            var f = new Fixture(); f.Transactions = new(f.Accounts, f.Categories); f.Snapshots = new(f.Transactions);
            await f.Home(home); f.Transaction = await f.AddTransaction(); return f;
        }
        public async Task Home(string currency)
        {
            var profile = await Profiles.GetOrCreateAsync(Owner, UserProfile.Bootstrap(OwnerKey.Create(Owner.Issuer, Owner.Subject), DateTimeOffset.UtcNow), default);
            await Profiles.TryUpdateAsync(Owner, profile.Update("Synthetic", CurrencyCode.Create(currency), DateTimeOffset.UtcNow), profile.Version, default);
        }
        public async Task<FinancialTransaction> AddTransaction()
        {
            var account = ExpenseTracker.Domain.Accounts.FinancialAccount.Create(OwnerKey.Create(Owner.Issuer, Owner.Subject), Guid.NewGuid().ToString(), "cash", CurrencyCode.Create("USD"), MoneyAmount.Create(0), DateTimeOffset.UtcNow);
            await Accounts.CreateAsync(Owner, account, default);
            var category = (await Categories.ListAsync(Owner, "expense", false, default))[0];
            var transaction = FinancialTransaction.Create(account.OwnerKey, account, category, "expense", MoneyAmount.Create(10), Date, "PRIVATE NOTE", DateTimeOffset.UtcNow, "PRIVATE MERCHANT");
            await Transactions.CreateAsync(Owner, transaction, default); return transaction;
        }
        public async Task Edit()
        {
            var current = (await Transactions.FindAsync(Owner, Transaction.Id, default))!;
            var account = (await Accounts.FindAsync(Owner, current.AccountId, default))!;
            var category = (await Categories.FindAsync(Owner, current.CategoryId, default))!;
            var updated = current.Update(account, category, "expense", MoneyAmount.Create(20), Date, null, current.Version, DateTimeOffset.UtcNow);
            Assert.True(await Transactions.TryUpdateAsync(Owner, updated, current.Version, false, false, default));
        }
    }
}
