using System.Globalization;
using System.Numerics;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Money;

namespace ExpenseTracker.Application.ExchangeRates;

public enum HistoricalRateStatus
{
    Available,
    Stale,
    Unavailable
}

public sealed record HistoricalRateRequest
{
    public HistoricalRateRequest(string sourceCurrency, string targetCurrency, DateOnly effectiveDate)
    {
        SourceCurrency = CurrencyCode.Create(sourceCurrency).Value;
        TargetCurrency = CurrencyCode.Create(targetCurrency).Value;
        if (effectiveDate == default)
            throw new DomainValidationException("effectiveDate", "Choose an effective date.");
        EffectiveDate = effectiveDate;
    }

    public string SourceCurrency { get; }
    public string TargetCurrency { get; }
    public DateOnly EffectiveDate { get; }
}

public sealed record HistoricalRateResult
{
    public HistoricalRateResult(HistoricalRateStatus status, string? rate, string provider,
        string dataSetVersion, DateOnly effectiveDate, DateTimeOffset? effectiveAt, DateTimeOffset retrievedAt,
        string? reason, string? sourceCurrency = null, string? targetCurrency = null, string? derivation = null)
    {
        if (!Enum.IsDefined(status))
            throw new DomainValidationException("status", "Choose a valid rate status.");
        if (effectiveDate == default)
            throw new DomainValidationException("effectiveDate", "Choose an effective date.");
        Provider = ValidateLabel(provider, "provider");
        DataSetVersion = ValidateLabel(dataSetVersion, "dataSetVersion");
        if (reason is { Length: > 200 })
            throw new DomainValidationException("reason", "Rate reason is too long.");
        if ((sourceCurrency is null) != (targetCurrency is null))
            throw new DomainValidationException("rate", "Rate currency pair must be complete.");
        SourceCurrency = sourceCurrency is null ? null : CurrencyCode.Create(sourceCurrency).Value;
        TargetCurrency = targetCurrency is null ? null : CurrencyCode.Create(targetCurrency!).Value;
        if (derivation is not null and not ("direct" or "inverse" or "same_currency"))
            throw new DomainValidationException("rate", "Rate derivation is invalid.");
        if (status == HistoricalRateStatus.Unavailable)
        {
            if (rate is not null || effectiveAt is not null)
                throw new DomainValidationException("rate", "An unavailable rate cannot contain a substitute value.");
        }
        else
        {
            RateValidation.Validate(rate);
        }
        Status = status;
        Rate = rate;
        EffectiveDate = effectiveDate;
        EffectiveAt = effectiveAt;
        RetrievedAt = retrievedAt;
        Reason = reason;
        Derivation = derivation;
    }

    public HistoricalRateStatus Status { get; }
    public string? Rate { get; }
    public string Provider { get; }
    public string DataSetVersion { get; }
    public DateOnly EffectiveDate { get; }
    public DateTimeOffset? EffectiveAt { get; }
    public DateTimeOffset RetrievedAt { get; }
    public string? Reason { get; }
    public string? SourceCurrency { get; }
    public string? TargetCurrency { get; }
    public string? Derivation { get; }

    internal static string ValidateLabel(string value, string field)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 100)
            throw new DomainValidationException(field, "Rate source label must contain 1 to 100 characters.");
        return value;
    }
}

public sealed record HistoricalRateCacheKey
{
    public HistoricalRateCacheKey(string provider, string dataSetVersion, string sourceCurrency,
        string targetCurrency, DateOnly effectiveDate)
    {
        Provider = HistoricalRateResult.ValidateLabel(provider, "provider");
        DataSetVersion = HistoricalRateResult.ValidateLabel(dataSetVersion, "dataSetVersion");
        var request = new HistoricalRateRequest(sourceCurrency, targetCurrency, effectiveDate);
        SourceCurrency = request.SourceCurrency;
        TargetCurrency = request.TargetCurrency;
        EffectiveDate = request.EffectiveDate;
    }

    public string Provider { get; }
    public string DataSetVersion { get; }
    public string SourceCurrency { get; }
    public string TargetCurrency { get; }
    public DateOnly EffectiveDate { get; }
}

public sealed record HistoricalRateCacheEntry
{
    public HistoricalRateCacheEntry(HistoricalRateCacheKey key, HistoricalRateResult result)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(result);
        if (key.Provider != result.Provider || key.DataSetVersion != result.DataSetVersion ||
            key.EffectiveDate != result.EffectiveDate ||
            result.SourceCurrency is not null && key.SourceCurrency != result.SourceCurrency ||
            result.TargetCurrency is not null && key.TargetCurrency != result.TargetCurrency)
            throw new DomainValidationException("rate", "Cached rate provenance does not match its key.");
        Key = key;
        Result = result;
    }

    public HistoricalRateCacheKey Key { get; }
    public HistoricalRateResult Result { get; }
}

internal static class RateValidation
{
    internal const int MaximumScale = 18;

    internal static void Validate(string? rate)
    {
        if (string.IsNullOrEmpty(rate) || rate.Length > 100 ||
            rate[0] is < '0' or > '9' || rate.Count(c => c == '.') > 1 ||
            rate.Any(c => c != '.' && (c < '0' || c > '9')))
            throw new DomainValidationException("rate", "Rate must be a positive invariant decimal string.");
        var point = rate.IndexOf('.');
        if (point == rate.Length - 1 || point >= 0 && rate.Length - point - 1 > MaximumScale)
            throw new DomainValidationException("rate", "Rate exceeds supported precision.");
        var digits = point < 0 ? rate : rate.Remove(point, 1);
        if (!BigInteger.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var value) || value <= 0)
            throw new DomainValidationException("rate", "Rate must be positive.");
    }
}
