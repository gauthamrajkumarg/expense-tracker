using System.Diagnostics.Metrics;
using ExpenseTracker.Application.Accounts;
using ExpenseTracker.Application.Categories;
using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Transactions;
using ExpenseTracker.Testing;
using Xunit;

namespace ExpenseTracker.UnitTests.Ledger;

public sealed class TransactionNormalizationBoundaryTests
{
    private static readonly UserIdentity Owner = new("issuer-private", "subject-private");
    private const string PrivateFailure = "subject-private transaction-private amount-71.23 provider-body-private";

    [Fact]
    public async Task Committed_create_and_update_survive_normalization_outage_with_bounded_failure_signal()
    {
        var failure = new ThrowingAccess(() => new InvalidOperationException(PrivateFailure));
        var fixture = await Fixture.Create(failure);
        using var metrics = new BoundaryMeasurements();
        var created = await fixture.Write("71.23");
        Assert.Equal(created, await fixture.Transactions.FindAsync(Owner, created.Id, default));
        var changed = await fixture.Service.UpdateAsync(Owner, created.Id,
            new(fixture.AccountId, fixture.CategoryId, "expense", "72.23", new DateOnly(2026, 10, 16), created.Version), default);
        Assert.Equal("72.23", changed.Amount.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(changed, await fixture.Transactions.FindAsync(Owner, changed.Id, default));
        Assert.Equal(2, metrics.Events.Count);
        Assert.All(metrics.Events, tags => AssertBounded(tags, "write", "failed"));
    }

    [Fact]
    public async Task Failed_snapshot_read_keeps_original_visible_and_emits_bounded_failure_signal()
    {
        var failure = new ThrowingAccess(() => new InvalidOperationException(PrivateFailure));
        var fixture = await Fixture.Create(failure);
        var created = await fixture.Write("71.23");
        using var metrics = new BoundaryMeasurements();
        var view = await fixture.Queries.GetNormalizationAsync(Owner, created, default);
        Assert.Null(view);
        Assert.Equal(created, await fixture.Transactions.FindAsync(Owner, created.Id, default));
        Assert.Single(metrics.Events);
        AssertBounded(metrics.Events[0], "read", "failed");
    }

    [Fact]
    public async Task Cancellation_after_commit_preserves_original_and_records_bounded_canceled_signal()
    {
        using var cancellation = new CancellationTokenSource();
        var failure = new ThrowingAccess(() =>
        {
            cancellation.Cancel();
            return new OperationCanceledException(cancellation.Token);
        });
        var fixture = await Fixture.Create(failure);
        using var metrics = new BoundaryMeasurements();
        var created = await fixture.Write("71.23", cancellation.Token);
        Assert.Equal(created, await fixture.Transactions.FindAsync(Owner, created.Id, default));
        Assert.Single(metrics.Events);
        AssertBounded(metrics.Events[0], "write", "canceled");
    }

    [Fact]
    public async Task Canceled_snapshot_read_propagates_without_reporting_an_outage()
    {
        using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        var failure = new ThrowingAccess(() => new OperationCanceledException(cancellation.Token));
        var fixture = await Fixture.Create(failure);
        var created = await fixture.Write("71.23");
        using var metrics = new BoundaryMeasurements();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fixture.Queries.GetNormalizationAsync(Owner, created, cancellation.Token));
        Assert.Empty(metrics.Events);
    }

    private static void AssertBounded(IReadOnlyDictionary<string, string> tags, string boundary, string outcome)
    {
        Assert.Equal(2, tags.Count);
        Assert.Equal(boundary, tags["boundary"]);
        Assert.Equal(outcome, tags["outcome"]);
        Assert.DoesNotContain(PrivateFailure, string.Join(' ', tags.Select(pair => pair.Key + pair.Value)));
    }

    private sealed class BoundaryMeasurements : IDisposable
    {
        private readonly MeterListener listener = new();
        public List<Dictionary<string, string>> Events { get; } = [];
        public BoundaryMeasurements()
        {
            listener.InstrumentPublished = (instrument, active) =>
            {
                if (instrument.Meter.Name == TransactionNormalizationService.TelemetryName
                    && instrument.Name == "normalization.boundary.failures") active.EnableMeasurementEvents(instrument);
            };
            listener.SetMeasurementEventCallback<long>((_, _, tags, _) =>
            {
                var captured = new Dictionary<string, string>();
                foreach (var tag in tags) captured.Add(tag.Key, tag.Value?.ToString() ?? "");
                Events.Add(captured);
            });
            listener.Start();
        }
        public void Dispose() => listener.Dispose();
    }

    private sealed class ThrowingAccess(Func<Exception> failure) : ITransactionNormalizationAccess
    {
        public Task<TransactionNormalizationSnapshot> NormalizeAsync(UserIdentity owner, Guid transactionId,
            Guid operationId, CancellationToken cancellationToken) => throw failure();
        public Task<TransactionNormalizationSnapshot?> NormalizeVersionAsync(UserIdentity owner, Guid transactionId,
            long expectedVersion, Guid operationId, CancellationToken cancellationToken) => throw failure();
        public Task<TransactionNormalizationView?> GetCurrentAsync(UserIdentity owner, Guid transactionId,
            CancellationToken cancellationToken) => throw failure();
    }

    private sealed class Fixture(TransactionService service, TransactionQueries queries, InMemoryTransactionRepository transactions,
        Guid accountId, Guid categoryId)
    {
        public TransactionService Service { get; } = service;
        public TransactionQueries Queries { get; } = queries;
        public InMemoryTransactionRepository Transactions { get; } = transactions;
        public Guid AccountId { get; } = accountId;
        public Guid CategoryId { get; } = categoryId;
        public Task<ExpenseTracker.Domain.Transactions.FinancialTransaction> Write(string amount, CancellationToken cancellationToken = default) =>
            Service.CreateAsync(Owner, new(Guid.NewGuid(), AccountId, CategoryId, "expense", amount, new DateOnly(2026, 10, 16)), cancellationToken);

        public static async Task<Fixture> Create(ITransactionNormalizationAccess normalization)
        {
            var accounts = new InMemoryFinancialAccountRepository();
            var categories = new InMemoryCategoryRepository();
            var transactions = new InMemoryTransactionRepository(accounts, categories);
            var writes = new InMemoryLedgerWriteCoordinator();
            var clock = TimeProvider.System;
            var account = await new FinancialAccountService(accounts, clock, writes)
                .CreateAsync(Owner, new("Wallet", "cash", "THB", "0"), default);
            var category = await new CategoryService(categories, transactions, clock, writes)
                .CreateAsync(Owner, new("Food", "expense"), default);
            return new(new TransactionService(transactions, accounts, categories, writes, clock, normalization),
                new TransactionQueries(transactions, normalization), transactions, account.Id, category.Id);
        }
    }
}
