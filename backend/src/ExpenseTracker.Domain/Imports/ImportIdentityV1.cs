using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Money;
using ExpenseTracker.Domain.Transactions;

namespace ExpenseTracker.Domain.Imports;

public static class ImportIdentityV1
{
    public static string StatementDigest(CsvStatement statement) => Hash("statement-v1", writer =>
    {
        writer.Write(statement.Headers.Count);
        foreach (var header in statement.Headers) writer.Write(header);
        writer.Write(statement.Rows.Count);
        foreach (var row in statement.Rows)
        {
            writer.Write(row.Cells.Count);
            foreach (var cell in row.Cells) writer.Write(cell);
        }
    });

    public static string FinancialFingerprint(ImportFinancialData value)
    {
        FinancialTransaction.ValidateType(value.TransactionType);
        if (value.Amount <= 0 || value.OccurredOn == default)
            throw new DomainValidationException("financial", "Valid original financial values are required.");
        var currency = CurrencyCode.Create(value.Currency).Value;
        return Hash("financial-v1", writer =>
        {
            writer.Write(value.OccurredOn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            writer.Write(value.TransactionType);
            writer.Write(value.Amount.ToString("0.############################", CultureInfo.InvariantCulture));
            writer.Write(currency);
            writer.Write(TransactionText.Normalize(value.Merchant) ?? "");
        });
    }

    // This key is always stored under the exact owner/account/source scope; it grants no access.
    public static string SourceIdentity(Guid sourceId, string? externalId, string statementDigest, int rowNumber)
    {
        if (sourceId == Guid.Empty || rowNumber is < 1 or > ImportLimits.MaxDataRows)
            throw new DomainValidationException("identity", "A source and logical data row are required.");
        return Hash("source-v1", writer =>
        {
            writer.Write(sourceId.ToString("D"));
            var hasExternalId = !string.IsNullOrWhiteSpace(externalId);
            writer.Write(hasExternalId);
            if (hasExternalId) writer.Write(externalId!);
            else
            {
                writer.Write(statementDigest);
                writer.Write(rowNumber);
            }
        });
    }

    // BinaryWriter strings carry byte-length prefixes, so delimiters and embedded newlines
    // cannot create ambiguous field/matrix encodings. Version and purpose are domain-separated.
    private static string Hash(string purpose, Action<BinaryWriter> encode)
    {
        using var bytes = new MemoryStream();
        using (var writer = new BinaryWriter(bytes, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(purpose);
            encode(writer);
        }
        return purpose + ":" + Convert.ToHexString(SHA256.HashData(bytes.GetBuffer().AsSpan(0, checked((int)bytes.Length))));
    }
}
