using System.Globalization;
using System.Numerics;
using ExpenseTracker.Application.Ledger;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Money;

namespace ExpenseTracker.Application.ExchangeRates;

public sealed record CurrencyConversion(MoneyAmount Amount, string UnroundedAmount, bool WasRounded, int MinorUnits);

public static class CurrencyConverter
{
    public static CurrencyConversion Convert(MoneyAmount source, CurrencyCode target, ExactDecimal rate)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        if (source.Value <= 0)
            throw new DomainValidationException("amount", "Amount must be positive.");
        var rateText = rate.ToString();
        RateValidation.Validate(rateText);

        var (amountDigits, amountScale) = Parts(ExactDecimal.FromDecimal(source.Value).ToString());
        var (rateDigits, rateScale) = Parts(rateText);
        var product = amountDigits * rateDigits;
        var productScale = amountScale + rateScale;
        var minorUnits = target.MinorUnits;
        var rounded = product;
        var wasRounded = false;
        if (productScale > minorUnits)
        {
            var divisor = BigInteger.Pow(10, productScale - minorUnits);
            rounded = BigInteger.DivRem(product, divisor, out var remainder);
            wasRounded = remainder != 0;
            if (remainder * 2 > divisor || remainder * 2 == divisor && !rounded.IsEven)
                rounded++;
        }
        else if (productScale < minorUnits)
        {
            rounded *= BigInteger.Pow(10, minorUnits - productScale);
        }

        var roundedText = AsDecimalText(rounded, minorUnits);
        if (!decimal.TryParse(roundedText, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount) ||
            ExactDecimal.FromDecimal(amount).ToString() != ExactDecimal.Parse(roundedText).ToString())
            throw new DomainValidationException("amount", "Converted amount exceeds supported decimal precision.");

        return new CurrencyConversion(MoneyAmount.Create(amount), AsDecimalText(product, productScale), wasRounded, minorUnits);
    }

    private static (BigInteger Digits, int Scale) Parts(string value)
    {
        var point = value.IndexOf('.');
        return (BigInteger.Parse(point < 0 ? value : value.Remove(point, 1), CultureInfo.InvariantCulture),
            point < 0 ? 0 : value.Length - point - 1);
    }

    private static string AsDecimalText(BigInteger digits, int scale)
    {
        var value = digits.ToString(CultureInfo.InvariantCulture);
        if (scale == 0) return value;
        value = value.PadLeft(scale + 1, '0');
        return value[..^scale] + "." + value[^scale..];
    }
}
