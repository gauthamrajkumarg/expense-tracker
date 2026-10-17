using ExpenseTracker.Domain.Common;

namespace ExpenseTracker.Domain.Money;

public sealed record CurrencyCode
{
    // Supported active currency/fund subset of SIX ISO 4217 List One, reviewed 2026-10-11:
    // https://www.six-group.com/en/products-services/financial-information/market-reference-data/data-standards.html
    // Excludes retired codes and special-purpose accounting, metal, testing and no-currency units.
    // Regional currencies XAF/XCD/XCG/XOF/XPF remain valid. Update only this allowlist as standards change.
    // Explicit codes keep validation independent of host locale data.
    private static readonly HashSet<string> Supported = new(
        ("AED AFN ALL AMD AOA ARS AUD AWG AZN BAM BBD BDT BHD BIF BMD BND BOB BOV BRL BSD BTN BWP BYN BZD " +
         "CAD CDF CHE CHF CHW CLF CLP CNY COP COU CRC CUP CVE CZK DJF DKK DOP DZD EGP ERN ETB EUR FJD FKP GBP GEL GHS GIP GMD GNF GTQ GYD " +
         "HKD HNL HTG HUF IDR ILS INR IQD IRR ISK JMD JOD JPY KES KGS KHR KMF KPW KRW KWD KYD KZT LAK LBP LKR LRD LSL LYD " +
         "MAD MDL MGA MKD MMK MNT MOP MRU MUR MVR MWK MXN MXV MYR MZN NAD NGN NIO NOK NPR NZD OMR PAB PEN PGK PHP PKR PLN PYG " +
         "QAR RON RSD RUB RWF SAR SBD SCR SDG SEK SGD SHP SLE SOS SRD SSP STN SVC SYP SZL THB TJS TMT TND TOP TRY TTD TWD TZS " +
         "UAH UGX USD USN UYI UYU UYW UZS VED VES VND VUV WST XAF XCD XCG XOF XPF YER ZAR ZMW ZWG").Split(' '),
        StringComparer.Ordinal);

    private CurrencyCode(string value) => Value = value;

    public string Value { get; }

    public int MinorUnits => CurrencyMinorUnits.For(this);

    public static CurrencyCode Create(string value)
    {
        var trimmed = value?.Trim();
        if (trimmed is null || trimmed.Length != 3 || !trimmed.All(char.IsAsciiLetter))
            throw new DomainValidationException("homeCurrency", "Choose a supported ISO 4217 currency code.");
        var normalized = trimmed.ToUpperInvariant();
        if (!Supported.Contains(normalized))
            throw new DomainValidationException("homeCurrency", "Choose a supported ISO 4217 currency code.");
        return new CurrencyCode(normalized);
    }
}
