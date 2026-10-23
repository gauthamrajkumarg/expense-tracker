using ExpenseTracker.Application.ExchangeRates;
using ExpenseTracker.Application.Ledger;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Money;
using Xunit;

namespace ExpenseTracker.UnitTests.Money;

public sealed class CurrencyConversionTests
{
    [Theory]
    [InlineData("10.01", "THB", "35.25", "352.85", true)]
    [InlineData("35", "USD", "0.0285", "1.00", true)]
    [InlineData("12.34", "USD", "1", "12.34", false)]
    [InlineData("1.5", "JPY", "1", "2", true)]
    [InlineData("2.5", "JPY", "1", "2", true)]
    [InlineData("1.005", "THB", "1", "1.00", true)]
    [InlineData("1.015", "THB", "1", "1.02", true)]
    public void Convert_multiplies_exactly_and_rounds_once_to_target_minor_units(
        string original, string target, string rate, string expected, bool rounded)
    {
        var source = MoneyAmount.Create(decimal.Parse(original, System.Globalization.CultureInfo.InvariantCulture));

        var result = CurrencyConverter.Convert(source, CurrencyCode.Create(target), ExactDecimal.Parse(rate));

        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), result.Amount.Value);
        Assert.Equal(rounded, result.WasRounded);
        Assert.Equal(decimal.Parse(original, System.Globalization.CultureInfo.InvariantCulture), source.Value);
    }

    [Fact]
    public void Convert_accepts_maximum_representable_amount_when_result_fits()
    {
        var result = CurrencyConverter.Convert(MoneyAmount.Create(decimal.MaxValue),
            CurrencyCode.Create("JPY"), ExactDecimal.Parse("1"));

        Assert.Equal(decimal.MaxValue, result.Amount.Value);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("0.0000000000000000001")]
    public void Convert_rejects_zero_negative_or_excessively_precise_rate(string rate)
    {
        Assert.Throws<DomainValidationException>(() => CurrencyConverter.Convert(
            MoneyAmount.Create(1), CurrencyCode.Create("THB"), ExactDecimal.Parse(rate)));
    }

    [Fact]
    public void Convert_rejects_result_that_overflows_decimal_without_changing_source()
    {
        var source = MoneyAmount.Create(decimal.MaxValue);

        Assert.Throws<DomainValidationException>(() => CurrencyConverter.Convert(
            source, CurrencyCode.Create("THB"), ExactDecimal.Parse("2")));
        Assert.Equal(decimal.MaxValue, source.Value);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    public void Convert_rejects_nonpositive_source_amount(string value)
    {
        var source = MoneyAmount.Create(decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture));

        Assert.Throws<DomainValidationException>(() => CurrencyConverter.Convert(
            source, CurrencyCode.Create("THB"), ExactDecimal.Parse("1")));
    }

    [Theory]
    [InlineData("JPY", 0)]
    [InlineData("THB", 2)]
    [InlineData("KWD", 3)]
    [InlineData("CLF", 4)]
    public void Minor_units_match_supported_currency_metadata(string code, int expected)
    {
        Assert.Equal(expected, CurrencyMinorUnits.For(CurrencyCode.Create(code)));
    }

    [Fact]
    public void Unsupported_currency_is_rejected_before_conversion()
    {
        Assert.Throws<DomainValidationException>(() => CurrencyCode.Create("ZZZ"));
    }
}
