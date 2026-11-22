using System.Globalization;
using System.Text;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Transactions;

namespace ExpenseTracker.Application.Transactions;

public sealed record UpdateClassificationCommand(Guid CategoryId, bool IsTaxDeductible,
    bool IsReimbursable, long Version, string? Note);

public sealed record CorrectionCursor(long NewVersion, Guid Id)
{
    public string Encode()
    {
        var value = $"{NewVersion.ToString("D19", CultureInfo.InvariantCulture)}|{Id:D}";
        return Convert.ToBase64String(Encoding.ASCII.GetBytes(value)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    public bool IsAfter(ClassificationCorrection correction) => correction.NewVersion < NewVersion ||
        correction.NewVersion == NewVersion && string.CompareOrdinal(correction.Id.ToString("D"), Id.ToString("D")) < 0;

    public static CorrectionCursor Decode(string encoded)
    {
        if (string.IsNullOrWhiteSpace(encoded) || encoded.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_')))
            throw Invalid();
        try
        {
            var padded = encoded.Replace('-', '+').Replace('_', '/');
            padded += new string('=', (4 - padded.Length % 4) % 4);
            var value = Encoding.ASCII.GetString(Convert.FromBase64String(padded));
            if (value.Length != 56 || value[19] != '|' ||
                !long.TryParse(value[..19], NumberStyles.None, CultureInfo.InvariantCulture, out var version) ||
                version <= 0 || !Guid.TryParseExact(value[20..], "D", out var id) || id == Guid.Empty)
                throw Invalid();
            var cursor = new CorrectionCursor(version, id);
            if (cursor.Encode() != encoded) throw Invalid();
            return cursor;
        }
        catch (Exception error) when (error is FormatException or ArgumentOutOfRangeException) { throw Invalid(); }
    }

    private static DomainValidationException Invalid() => new("cursor", "The pagination cursor is invalid.");
}

public sealed record CorrectionPage(IReadOnlyList<ClassificationCorrection> Items, string? NextCursor);
