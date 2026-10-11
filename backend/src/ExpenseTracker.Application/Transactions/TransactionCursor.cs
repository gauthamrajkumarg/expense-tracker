using System.Globalization;
using System.Text;
using ExpenseTracker.Domain.Common;

namespace ExpenseTracker.Application.Transactions;

// Only order keys travel in the cursor. Identity always comes from the authenticated caller.
public sealed record TransactionCursor(DateOnly OccurredOn, Guid Id)
{
    public string Encode() => Convert.ToBase64String(Encoding.ASCII.GetBytes($"{OccurredOn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}|{Id:D}"))
        .TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public bool IsAfter(DateOnly occurredOn, Guid id) => occurredOn < OccurredOn ||
        (occurredOn == OccurredOn && string.CompareOrdinal(id.ToString("D"), Id.ToString("D")) < 0);

    public static TransactionCursor Decode(string encoded)
    {
        if (encoded is null || encoded.Length != 63 || encoded.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_')))
            throw Invalid();
        try
        {
            var value = Encoding.ASCII.GetString(Convert.FromBase64String(encoded.Replace('-', '+').Replace('_', '/') + "="));
            if (value.Length != 47 || value[10] != '|' ||
                !DateOnly.TryParseExact(value[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ||
                date == default || !Guid.TryParseExact(value[11..], "D", out var id) || id == Guid.Empty)
                throw Invalid();
            var cursor = new TransactionCursor(date, id);
            if (cursor.Encode() != encoded) throw Invalid();
            return cursor;
        }
        catch (FormatException) { throw Invalid(); }
    }

    private static DomainValidationException Invalid() => new("cursor", "The pagination cursor is invalid.");
}
