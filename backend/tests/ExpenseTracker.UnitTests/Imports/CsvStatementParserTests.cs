using Xunit;
using System.Text;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Imports;

namespace ExpenseTracker.UnitTests.Imports;

public sealed class CsvStatementParserTests
{
    [Fact]
    public void ParsesEscapesQuotedNewlinesAndStableOrdinals()
    {
        var result = Parse("date,,date\r\n\"one\"\"two\",\"line\r\nbreak\",\"\"\r\na,b,c\r\n");
        Assert.Equal(["date", "", "date"], result.Headers);
        Assert.Equal(["one\"two", "line\nbreak", ""], result.Rows[0].Cells);
        Assert.Equal(1, result.Rows[0].RowNumber);
        Assert.Equal(2, result.Rows[1].RowNumber);
        Assert.Equal(["Column 1 (date)", "Column 2", "Column 3 (date)"], result.HeaderLabels);
    }

    [Theory]
    [InlineData("a,b\n\"unterminated,b")]
    [InlineData("a,b\nx\"x,b")]
    [InlineData("a,b\n\"x\"extra,b")]
    [InlineData("a,b\nx")]
    [InlineData("a,b\nx,y,z")]
    [InlineData("a\rx")]
    [InlineData("a\nx\0")]
    [InlineData("a\nx\u0001")]
    [InlineData("")]
    public void RejectsMalformedGrammarWithSafeMessage(string csv)
    {
        var error = Assert.Throws<DomainValidationException>(() => Parse(csv));
        Assert.Equal("csv", error.Field);
        if (csv.Length > 0) Assert.DoesNotContain(csv, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RejectsInvalidUtf8() => Assert.Throws<DomainValidationException>(() => CsvStatementParser.Parse(new byte[] { 0xff, 0xfe, 0x61 }));

    [Fact]
    public void EnforcesDecodedByteLimit() => Assert.Throws<DomainValidationException>(() => CsvStatementParser.Parse(new byte[2 * 1024 * 1024 + 1]));

    [Fact]
    public void EnforcesHeaderColumnAndCellLimits()
    {
        Assert.Throws<DomainValidationException>(() => Parse(new string('h', 201)));
        Assert.Throws<DomainValidationException>(() => Parse(string.Join(',', Enumerable.Repeat("h", 33))));
        Assert.Throws<DomainValidationException>(() => Parse("h\n" + new string('x', 4097)));
        Assert.Equal(4096, Parse("h\n" + new string('x', 4096)).Rows[0].Cells[0].Length);
    }

    [Fact]
    public void CountsLogicalRecordsRatherThanQuotedNewlines()
    {
        Assert.Equal(5000, Parse("h\n" + string.Concat(Enumerable.Repeat("\"x\ny\"\n", 5000))).Rows.Count);
        Assert.Throws<DomainValidationException>(() => Parse("h\n" + string.Concat(Enumerable.Repeat("x\n", 5001))));
    }

    internal static CsvStatement Parse(string value) => CsvStatementParser.Parse(Encoding.UTF8.GetBytes(value));
}
