using System.Globalization;
using ExpenseTracker.Application.ExchangeRates;
using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Ledger;
using ExpenseTracker.Application.Profiles;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Money;
using ExpenseTracker.Domain.Transactions;

namespace ExpenseTracker.Application.Transactions;

public sealed class TransactionNormalizationService(ITransactionRepository transactions, IUserProfileRepository profiles,
    ITransactionNormalizationRepository snapshots, IHistoricalExchangeRateProvider provider, IExchangeRateCache cache, TimeProvider time)
    : ITransactionNormalizationAccess
{
    public const string TelemetryName = "ExpenseTracker.Normalization";

    public async Task<TransactionNormalizationSnapshot> NormalizeAsync(UserIdentity owner, Guid transactionId, Guid operationId, CancellationToken cancellationToken)
    {
        ValidateOperation(operationId); cancellationToken.ThrowIfCancellationRequested();
        if (transactionId == Guid.Empty) throw new DomainValidationException("transactionId", "Choose a transaction.");
        var transaction = await transactions.FindAsync(owner, transactionId, cancellationToken) ?? throw new LedgerNotFoundException();
        var operation = await Operation(owner, operationId, cancellationToken);
        return await Normalize(owner, transaction, operation, cancellationToken);
    }

    public async Task<TransactionNormalizationSnapshot?> NormalizeVersionAsync(UserIdentity owner, Guid transactionId,
        long expectedVersion, Guid operationId, CancellationToken cancellationToken)
    {
        ValidateOperation(operationId); cancellationToken.ThrowIfCancellationRequested();
        if (transactionId == Guid.Empty) throw new DomainValidationException("transactionId", "Choose a transaction.");
        var transaction = await transactions.FindAsync(owner, transactionId, cancellationToken);
        if (transaction is null || transaction.Version != expectedVersion) return null;
        var operation = await Operation(owner, operationId, cancellationToken);
        return await Normalize(owner, transaction, operation, cancellationToken);
    }

    public async Task<TransactionNormalizationView?> GetCurrentAsync(UserIdentity owner, Guid transactionId, CancellationToken cancellationToken)
    {
        var transaction = await transactions.FindAsync(owner, transactionId, cancellationToken) ?? throw new LedgerNotFoundException();
        var snapshot = await snapshots.FindCurrentAsync(owner, transactionId, transaction.Version, cancellationToken);
        var profile = await profiles.FindAsync(owner, cancellationToken);
        if (snapshot is null || (await transactions.FindAsync(owner, transactionId, cancellationToken))?.Version != transaction.Version) return null;
        return new(snapshot, profile?.HomeCurrency?.Value != snapshot.TargetCurrency);
    }

    public async Task<RecalculationPage> RecalculatePageAsync(UserIdentity owner, Guid operationId, string? cursor, int limit, CancellationToken cancellationToken)
    {
        ValidateOperation(operationId); cancellationToken.ThrowIfCancellationRequested();
        if (limit is < 1 or > 100) throw new DomainValidationException("limit", "Choose a page size between 1 and 100.");
        TransactionCursor? position = null;
        if (cursor is not null)
        {
            if (!Guid.TryParseExact(cursor, "N", out var parsed) || parsed == Guid.Empty || parsed.ToString("N") != cursor)
                throw InvalidCursor();
            position = (await snapshots.FindContinuationAsync(owner, operationId, cursor, cancellationToken))?.Position ?? throw InvalidCursor();
        }
        var operation = await Operation(owner, operationId, cancellationToken);
        var page = await transactions.ListAsync(owner, new(), position, limit + 1, cancellationToken);
        int available = 0, same = 0, stale = 0, unavailable = 0, failed = 0;
        foreach (var transaction in page.Take(limit))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var result = await Normalize(owner, transaction, operation, cancellationToken);
                switch (result.Status)
                {
                    case "available": available++; break;
                    case "same_currency": same++; break;
                    case "stale": stale++; break;
                    default: unavailable++; break;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception) { failed++; }
        }
        cancellationToken.ThrowIfCancellationRequested();
        string? next = null;
        if (page.Count > limit)
        {
            var last = page[limit - 1];
            next = (await snapshots.GetOrCreateContinuationAsync(owner, operationId, new(last.OccurredOn, last.Id), cancellationToken)).Token;
        }
        return new(available, same, stale, unavailable, failed, next, operation.TargetCurrency);
    }

    private async Task<NormalizationOperation> Operation(UserIdentity owner, Guid operationId, CancellationToken ct)
    {
        var existing = await snapshots.FindOperationAsync(owner, operationId, ct);
        if (existing is not null) return existing;
        var home = (await profiles.FindAsync(owner, ct))?.HomeCurrency ?? throw new DomainValidationException("homeCurrency", "Choose a home currency before normalization.");
        return await snapshots.GetOrCreateOperationAsync(owner, new(operationId, home.Value), ct);
    }

    private async Task<TransactionNormalizationSnapshot> Normalize(UserIdentity owner, FinancialTransaction transaction, NormalizationOperation operation, CancellationToken ct)
    {
        using var telemetry = new NormalizationTelemetry(provider.Provider, transaction.Currency.Value == operation.TargetCurrency);
        try
        {
            var result = await NormalizeCore(owner, transaction, operation, telemetry, ct);
            telemetry.Complete(result.Status);
            return result;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { telemetry.Complete("canceled"); throw; }
    }

    private async Task<TransactionNormalizationSnapshot> NormalizeCore(UserIdentity owner, FinancialTransaction transaction,
        NormalizationOperation operation, NormalizationTelemetry telemetry, CancellationToken ct)
    {
        var replay = await snapshots.FindReplayAsync(owner, operation.OperationId, transaction.Id, transaction.Version, operation.TargetCurrency, ct);
        if (replay is not null) { telemetry.Cache("replay"); await RequireCurrent(owner, transaction, ct); return replay; }
        var target = CurrencyCode.Create(operation.TargetCurrency);
        var same = target == transaction.Currency;
        HistoricalRateResult rate;
        if (same)
            rate = new(HistoricalRateStatus.Available, "1", "same-currency", "1", transaction.OccurredOn, null, time.GetUtcNow(), null,
                transaction.Currency.Value, target.Value, "same_currency");
        else
        {
            var key = new HistoricalRateCacheKey(provider.Provider, provider.DataSetVersion, transaction.Currency.Value, target.Value, transaction.OccurredOn);
            telemetry.Cache("miss");
            var cached = await cache.FindAsync(key, ct);
            if (cached is not null)
            {
                telemetry.Cache("hit");
                // Validate even custom cache implementations at the Application trust boundary.
                rate = new HistoricalRateCacheEntry(key, cached.Result).Result;
            }
            else
            {
                try { rate = await provider.GetAsync(new(transaction.Currency.Value, target.Value, transaction.OccurredOn), ct); }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (DomainValidationException) { throw; }
                catch (Exception error)
                {
                    rate = new(HistoricalRateStatus.Unavailable, null, key.Provider, key.DataSetVersion, transaction.OccurredOn,
                        null, time.GetUtcNow(), error is OperationCanceledException or TimeoutException ? "provider_timeout" : "provider_failure",
                        transaction.Currency.Value, target.Value);
                }
                var entry = new HistoricalRateCacheEntry(key, rate);
                if (rate.Status != HistoricalRateStatus.Unavailable) await cache.StoreAsync(entry, ct);
            }
        }
        var status = same ? "same_currency" : rate.Status switch
        { HistoricalRateStatus.Available => "available", HistoricalRateStatus.Stale => "stale", _ => "unavailable" };
        var converted = rate.Status == HistoricalRateStatus.Available
            ? CurrencyConverter.Convert(transaction.Amount, target, ExactDecimal.Parse(rate.Rate!)).Amount.Value.ToString("F" + target.MinorUnits, CultureInfo.InvariantCulture)
            : null;
        var snapshot = new TransactionNormalizationSnapshot(Guid.NewGuid(), transaction.OwnerKey, operation.OperationId,
            transaction.Id, transaction.Version, ExactDecimal.FromDecimal(transaction.Amount.Value).ToString(), transaction.Currency.Value,
            converted, target.Value, rate.Rate, rate.Provider, rate.DataSetVersion, rate.EffectiveDate, rate.EffectiveAt, rate.RetrievedAt,
            time.GetUtcNow(), "midpoint_to_even", target.MinorUnits, status, SafeReason(rate.Reason, status), rate.Derivation);
        await RequireCurrent(owner, transaction, ct);
        var persisted = await snapshots.AppendIfCurrentAsync(owner, snapshot, ct) ?? throw Changed();
        await RequireCurrent(owner, transaction, ct);
        return persisted;
    }

    private async Task RequireCurrent(UserIdentity owner, FinancialTransaction transaction, CancellationToken ct)
    {
        if ((await transactions.FindAsync(owner, transaction.Id, ct))?.Version != transaction.Version) throw Changed();
    }
    private static string? SafeReason(string? reason, string status) => status is "available" or "same_currency" ? null : reason switch
    { "provider_failure" or "provider_timeout" or "not_configured" or "missing_date" or "missing_pair" or "stale_fixture" => reason, _ => status == "stale" ? "stale_rate" : "rate_unavailable" };
    private static void ValidateOperation(Guid operation) { if (operation == Guid.Empty) throw new DomainValidationException("operationId", "A non-empty operation ID is required."); }
    private static DomainValidationException InvalidCursor() => new("cursor", "The recalculation cursor is invalid.");
    private static LedgerConflictException Changed() => new("The transaction changed. Retry using its current version.");
}
