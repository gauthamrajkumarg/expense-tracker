using Xunit;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Imports;

namespace ExpenseTracker.UnitTests.Imports;

public sealed class ImportRowParserTests
{
    private static readonly ImportMapping Signed = new(0, "yyyy-MM-dd", ImportNumberConvention.InvariantDecimal, ImportAmountMode.SignedPositiveIncome, AmountColumn: 1, CurrencyColumn: 2, MerchantColumn: 3);

    [Fact]
    public void MapsByOrdinalPreservingSourceAndCanonicalValues()
    {
        var statement = CsvStatementParserTests.Parse("same,same,currency,merchant\n2026-10-01,-12.3400,usd,  Cafe  \n");
        var row = Assert.Single(ImportRowParser.Parse(statement, Signed, "USD"));
        Assert.Empty(row.Issues);
        Assert.Equal("-12.3400", row.Original.Amount);
        Assert.Equal("  Cafe  ", row.Original.Merchant);
        Assert.Equal(new DateOnly(2026, 10, 1), row.Financial!.OccurredOn);
        Assert.Equal(12.34m, row.Financial.Amount);
        Assert.Equal("expense", row.Financial.TransactionType);
        Assert.Equal("USD", row.Financial.Currency);
    }

    [Theory]
    [InlineData("dd/MM/yyyy", "31/10/2026", ImportNumberConvention.EnUsGrouping, "1,234.56", 1234.56)]
    [InlineData("MM/dd/yyyy", "10/31/2026", ImportNumberConvention.EnGbGrouping, "1,234.56", 1234.56)]
    [InlineData("yyyy-MM-dd", "2026-10-31", ImportNumberConvention.DeDeGrouping, "1.234,56", 1234.56)]
    public void UsesOnlyExplicitDateAndNumberRules(string dateFormat, string date, ImportNumberConvention numbers, string amount, decimal expected)
    {
        var row = Parse(date, amount, Signed with { DateFormat = dateFormat, NumberConvention = numbers });
        Assert.Empty(row.Issues);
        Assert.Equal(expected, row.Financial!.Amount);
    }

    [Theory]
    [InlineData("2026-02-30", "1")]
    [InlineData("10/01/2026", "1")]
    [InlineData("2026-1-01", "1")]
    [InlineData("2026-10-01", "0")]
    [InlineData("2026-10-01", "1e2")]
    [InlineData("2026-10-01", "1,234")]
    [InlineData("2026-10-01", "79228162514264337593543950336")]
    [InlineData("2026-10-01", "0.12345678901234567890123456789")]
    public void RejectsInvalidValuesWithoutRoundingOrDateGuessing(string date, string amount)
    {
        var row = Parse(date, amount, Signed);
        Assert.Null(row.Financial);
        Assert.NotEmpty(row.Issues);
        Assert.All(row.Issues, issue => Assert.DoesNotContain(amount, issue.Code, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("12,34.56")]
    [InlineData("1234,567.89")]
    [InlineData("1,,234")]
    [InlineData("1.234,56")]
    public void RejectsUnsupportedGrouping(string amount) => Assert.NotEmpty(Parse("2026-10-01", amount, Signed with { NumberConvention = ImportNumberConvention.EnUsGrouping }).Issues);

    [Theory]
    [InlineData("12", "", "expense")]
    [InlineData("", "12", "income")]
    [InlineData("12", "0", null)]
    [InlineData("12", "2", null)]
    [InlineData("-12", "", null)]
    [InlineData("", "", null)]
    public void DebitCreditRequiresExactlyOnePopulatedPositiveValue(string debit, string credit, string? expectedType)
    {
        var statement = CsvStatementParserTests.Parse($"date,debit,credit\n2026-10-01,{debit},{credit}\n");
        var mapping = new ImportMapping(0, "yyyy-MM-dd", ImportNumberConvention.InvariantDecimal, ImportAmountMode.DebitCredit, DebitColumn: 1, CreditColumn: 2);
        var row = Assert.Single(ImportRowParser.Parse(statement, mapping, "USD"));
        Assert.Equal(expectedType, row.Financial?.TransactionType);
        Assert.Equal(expectedType is null, row.Issues.Count > 0);
    }

    [Fact]
    public void RejectsCurrencyMismatchAndInvalidMapping()
    {
        Assert.Contains(Parse("2026-10-01", "1", Signed, "EUR").Issues, x => x.Code == "currency_mismatch");
        Assert.Contains(Parse("2026-10-01", "1", Signed, "ZZZ").Issues, x => x.Code == "currency_invalid");
        Assert.Throws<DomainValidationException>(() => Parse("2026-10-01", "1", Signed with { DateColumn = 9 }));
        Assert.Throws<DomainValidationException>(() => Parse("2026-10-01", "1", Signed with { DateFormat = "d" }));
        Assert.Throws<DomainValidationException>(() => Parse("2026-10-01", "1", Signed with { AmountColumn = null }));
    }

    [Fact]
    public void PositiveExpenseModeUsesAccountCurrencyWhenOmitted()
    {
        var row = Parse("2026-10-01", "+12.00", Signed with { AmountMode = ImportAmountMode.SignedPositiveExpense, CurrencyColumn = null });
        Assert.Equal("expense", row.Financial!.TransactionType);
        Assert.Equal("USD", row.Financial.Currency);
    }

    private static ParsedImportRow Parse(string date, string amount, ImportMapping mapping, string currency = "USD") =>
        Assert.Single(ImportRowParser.Parse(CsvStatementParserTests.Parse($"date,amount,currency,merchant\n{date},\"{amount}\",{currency},Cafe\n"), mapping, "USD"));
}
