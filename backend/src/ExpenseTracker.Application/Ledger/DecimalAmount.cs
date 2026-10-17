using System.Globalization;
using ExpenseTracker.Domain.Common;

namespace ExpenseTracker.Application.Ledger;

public static class DecimalAmount
{
    public static decimal Parse(string value, string field)
    {
        if (value is null || value.Length > 100 || !decimal.TryParse(value,
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount))
            throw new DomainValidationException(field, "Amount must be a representable decimal string.");
        // decimal.TryParse can round excess precision. Compare canonical decimal digits
        // so no financial input is silently altered, including tiny values rounding to zero.
        if (Canonical(value) != Canonical(amount.ToString("0.############################", CultureInfo.InvariantCulture)))
            throw new DomainValidationException(field, "Amount exceeds supported decimal precision.");
        return amount;
    }

    private static string Canonical(string value)
    {
        var negative = value.StartsWith('-');
        if (value.StartsWith('-') || value.StartsWith('+')) value = value[1..];
        var parts = value.Split('.', 2);
        var whole = parts[0].TrimStart('0');
        if (whole.Length == 0) whole = "0";
        var fraction = parts.Length == 2 ? parts[1].TrimEnd('0') : "";
        var zero = whole == "0" && fraction.Length == 0;
        return (negative && !zero ? "-" : "") + whole + (fraction.Length == 0 ? "" : "." + fraction);
    }
}
