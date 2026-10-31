using Xunit;
using System.Text;
using ExpenseTracker.Domain.Imports;

namespace ExpenseTracker.UnitTests.Imports;

public sealed class ImportIdentityTests
{
    [Fact]
    public void EquivalentCsvBytesHaveSameDigestAndEqualRowsRemainDistinct()
    {
        var a = CsvStatementParser.Parse(Encoding.UTF8.GetBytes("date,amount\n2026-10-01,12.00\n"));
        var b = CsvStatementParser.Parse(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes("\"date\",amount\r\n2026-10-01,\"12.00\"\r\n")).ToArray());
        var digest = ImportIdentityV1.StatementDigest(a);
        Assert.Equal(digest, ImportIdentityV1.StatementDigest(b));
        var source = Guid.NewGuid();
        Assert.NotEqual(ImportIdentityV1.SourceIdentity(source, null, digest, 1), ImportIdentityV1.SourceIdentity(source, null, digest, 2));
        Assert.Equal(ImportIdentityV1.SourceIdentity(source, null, digest, 1), ImportIdentityV1.SourceIdentity(source, "  ", digest, 1));
        Assert.NotEqual(digest, ImportIdentityV1.StatementDigest(CsvStatementParserTests.Parse("date,amount\n2026-10-01,12.01\n")));
    }

    [Fact]
    public void ExternalIdentityIsOrdinalAndIndependentOfStatementAndRow()
    {
        var source = Guid.NewGuid();
        Assert.Equal(ImportIdentityV1.SourceIdentity(source, "ID", "a", 1), ImportIdentityV1.SourceIdentity(source, "ID", "b", 2));
        Assert.NotEqual(ImportIdentityV1.SourceIdentity(source, "ID", "a", 1), ImportIdentityV1.SourceIdentity(source, "id", "a", 1));
        Assert.NotEqual(ImportIdentityV1.SourceIdentity(source, "ID", "a", 1), ImportIdentityV1.SourceIdentity(source, " ID ", "a", 1));
        Assert.NotEqual(ImportIdentityV1.SourceIdentity(source, "ID", "a", 1), ImportIdentityV1.SourceIdentity(Guid.NewGuid(), "ID", "a", 1));
    }

    [Fact]
    public void FingerprintUsesExactFinancialValuesAndNormalizedMerchant()
    {
        var value = new ImportFinancialData(new DateOnly(2026, 10, 1), "expense", 12.00m, "USD", "  café\tshop ");
        Assert.Equal(ImportIdentityV1.FinancialFingerprint(value), ImportIdentityV1.FinancialFingerprint(value with { Amount = 12m, Merchant = "CAFÉ SHOP" }));
        Assert.NotEqual(ImportIdentityV1.FinancialFingerprint(value), ImportIdentityV1.FinancialFingerprint(value with { Amount = 12.01m }));
        Assert.NotEqual(ImportIdentityV1.FinancialFingerprint(value), ImportIdentityV1.FinancialFingerprint(value with { TransactionType = "income" }));
        Assert.NotEqual(ImportIdentityV1.FinancialFingerprint(value), ImportIdentityV1.FinancialFingerprint(value with { Currency = "EUR" }));
        Assert.NotEqual(ImportIdentityV1.StatementDigest(CsvStatementParserTests.Parse("a,b\nx,y\n")), ImportIdentityV1.StatementDigest(CsvStatementParserTests.Parse("a\n\"x,y\"\n")));
    }
}
