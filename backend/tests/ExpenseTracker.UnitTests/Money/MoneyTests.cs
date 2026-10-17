using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Money;
using Xunit;

namespace ExpenseTracker.UnitTests.Money;

public sealed class MoneyTests
{
    [Theory]
    [InlineData("usd", "USD")]
    [InlineData(" EUR ", "EUR")]
    [InlineData("thb", "THB")]
    [InlineData("JPY", "JPY")]
    [InlineData("xcg", "XCG")]
    [InlineData("zwg", "ZWG")]
    [InlineData("clf", "CLF")]
    public void CurrencyCode_normalizes_supported_iso_code(string input, string expected)
    {
        Assert.Equal(expected, CurrencyCode.Create(input).Value);
    }

    [Theory]
    [InlineData("ZZZ")]
    [InlineData("US")]
    [InlineData("USDD")]
    [InlineData("U$D")]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(null)]
    [InlineData("ANG")]
    [InlineData("BGN")]
    [InlineData("XAU")]
    [InlineData("XTS")]
    [InlineData("XXX")]
    [InlineData("uſd")]
    [InlineData("ＵＳＤ")]
    [InlineData("U SD")]
    public void CurrencyCode_rejects_unknown_or_malformed_code(string? input)
    {
        Assert.Throws<DomainValidationException>(() => CurrencyCode.Create(input!));
    }

    [Theory]
    [InlineData("-1234567890.123456789012345678")]
    [InlineData("0")]
    [InlineData("79228162514264337593543950335")]
    public void MoneyAmount_preserves_signed_decimal_precision(string input)
    {
        var value = decimal.Parse(input, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(value, MoneyAmount.Create(value).Value);
    }
}
