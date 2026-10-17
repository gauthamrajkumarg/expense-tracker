namespace ExpenseTracker.Domain.Money;

public static class CurrencyMinorUnits
{
    // ISO 4217 minor units for the supported CurrencyCode allowlist. All other
    // supported codes have two minor units. Update with that allowlist.
    private static readonly HashSet<string> Zero = new(StringComparer.Ordinal)
    {
        "BIF", "CLP", "DJF", "GNF", "ISK", "JPY", "KMF", "KRW", "PYG",
        "RWF", "UGX", "UYI", "VND", "VUV", "XAF", "XOF", "XPF"
    };

    private static readonly HashSet<string> Three = new(StringComparer.Ordinal)
    {
        "BHD", "IQD", "JOD", "KWD", "LYD", "OMR", "TND"
    };

    private static readonly HashSet<string> Four = new(StringComparer.Ordinal)
    {
        "CLF", "UYW"
    };

    public static int For(CurrencyCode currency)
    {
        ArgumentNullException.ThrowIfNull(currency);
        return Zero.Contains(currency.Value) ? 0
            : Three.Contains(currency.Value) ? 3
            : Four.Contains(currency.Value) ? 4
            : 2;
    }
}
