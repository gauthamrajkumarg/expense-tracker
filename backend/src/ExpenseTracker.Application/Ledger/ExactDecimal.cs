using System.Globalization;
using System.Numerics;

namespace ExpenseTracker.Application.Ledger;

public readonly record struct ExactDecimal
{
    private ExactDecimal(BigInteger significand, int scale)
    {
        while (scale > 0 && BigInteger.Remainder(significand, 10) == 0)
        {
            significand /= 10;
            scale--;
        }
        Significand = significand;
        Scale = scale;
    }

    private BigInteger Significand { get; }
    private int Scale { get; }

    public static ExactDecimal Zero => new(BigInteger.Zero, 0);

    public static ExactDecimal FromDecimal(decimal value)
    {
        var bits = decimal.GetBits(value);
        var scale = (bits[3] >> 16) & 0xff;
        var significand = ((BigInteger)(uint)bits[2] << 64) | ((BigInteger)(uint)bits[1] << 32) | (uint)bits[0];
        return new((bits[3] & int.MinValue) == 0 ? significand : -significand, scale);
    }

    public static ExactDecimal Parse(string value)
    {
        var exponentIndex = value.IndexOfAny(['e', 'E']);
        var exponent = exponentIndex < 0 ? 0 : int.Parse(value[(exponentIndex + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        var mantissa = exponentIndex < 0 ? value : value[..exponentIndex];
        var negative = mantissa.StartsWith('-');
        if (negative || mantissa.StartsWith('+')) mantissa = mantissa[1..];
        var decimalIndex = mantissa.IndexOf('.');
        var scale = (decimalIndex < 0 ? 0 : mantissa.Length - decimalIndex - 1) - exponent;
        var digits = decimalIndex < 0 ? mantissa : mantissa.Remove(decimalIndex, 1);
        BigInteger significand;
        try
        {
            significand = BigInteger.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture);
        }
        catch (FormatException error)
        {
            throw new FormatException($"Exact decimal '{value}' produced invalid significand '{digits}'.", error);
        }
        if (scale < 0)
        {
            significand *= BigInteger.Pow(10, -scale);
            scale = 0;
        }
        return new(negative ? -significand : significand, scale);
    }

    public static ExactDecimal Sum(IEnumerable<decimal> values) =>
        values.Aggregate(Zero, (total, value) => total + FromDecimal(value));

    public static ExactDecimal operator +(ExactDecimal left, ExactDecimal right)
    {
        var scale = Math.Max(left.Scale, right.Scale);
        return new(
            left.Significand * BigInteger.Pow(10, scale - left.Scale)
            + right.Significand * BigInteger.Pow(10, scale - right.Scale),
            scale);
    }

    public static ExactDecimal operator -(ExactDecimal left, ExactDecimal right) =>
        left + new ExactDecimal(-right.Significand, right.Scale);

    public override string ToString()
    {
        var negative = Significand.Sign < 0;
        var digits = BigInteger.Abs(Significand).ToString(CultureInfo.InvariantCulture);
        if (Scale == 0) return (negative ? "-" : "") + digits;
        digits = digits.PadLeft(Scale + 1, '0');
        return (negative ? "-" : "") + digits[..^Scale] + "." + digits[^Scale..];
    }
}
