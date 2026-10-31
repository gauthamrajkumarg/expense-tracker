using System.Text;
using ExpenseTracker.Domain.Common;

namespace ExpenseTracker.Domain.Imports;

public sealed record CsvStatement(IReadOnlyList<string> Headers, IReadOnlyList<CsvStatementRow> Rows, IReadOnlyList<string> HeaderLabels);
public sealed record CsvStatementRow(int RowNumber, IReadOnlyList<string> Cells);

public static class CsvStatementParser
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public static CsvStatement Parse(ReadOnlyMemory<byte> bytes)
    {
        if (bytes.Length is 0 or > ImportLimits.MaxDecodedBytes) throw Invalid();
        string text;
        try { text = StrictUtf8.GetString(bytes.Span); }
        catch (DecoderFallbackException) { throw Invalid(); }
        var position = text.StartsWith('\uFEFF') ? 1 : 0;
        if (position == text.Length) throw Invalid();
        var headers = ReadRecord(ImportLimits.MaxHeaderCharacters);
        var rows = new List<CsvStatementRow>();
        while (position < text.Length)
        {
            if (rows.Count >= ImportLimits.MaxDataRows) throw Invalid();
            var cells = ReadRecord(ImportLimits.MaxCellCharacters);
            if (cells.Length != headers.Length) throw Invalid();
            rows.Add(new(rows.Count + 1, Array.AsReadOnly(cells)));
        }
        var repeats = headers.GroupBy(x => x, StringComparer.Ordinal).Where(x => x.Count() > 1).Select(x => x.Key).ToHashSet(StringComparer.Ordinal);
        var labels = headers.Select((header, index) => string.IsNullOrWhiteSpace(header) ? $"Column {index + 1}"
            : repeats.Contains(header) ? $"Column {index + 1} ({header})" : header).ToArray();
        return new(Array.AsReadOnly(headers), rows.AsReadOnly(), Array.AsReadOnly(labels));

        string[] ReadRecord(int limit)
        {
            var cells = new List<string>();
            while (true)
            {
                if (cells.Count >= ImportLimits.MaxColumns) throw Invalid();
                var quoted = position < text.Length && text[position] == '"';
                if (quoted) position++;
                var field = new StringBuilder();
                var closed = !quoted;
                while (position < text.Length)
                {
                    var ch = text[position];
                    if (quoted && ch == '"')
                    {
                        position++;
                        if (position < text.Length && text[position] == '"') { position++; Append('"'); continue; }
                        closed = true;
                        break;
                    }
                    if (!quoted && ch is ',' or '\r' or '\n') break;
                    if (!quoted && ch == '"') throw Invalid();
                    position++;
                    if (ch == '\r')
                    {
                        if (position >= text.Length || text[position++] != '\n') throw Invalid();
                        ch = '\n';
                    }
                    if (char.IsControl(ch) && ch is not ('\n' or '\t')) throw Invalid();
                    Append(ch);
                }
                if (!closed) throw Invalid();
                cells.Add(field.ToString());
                if (position == text.Length) return cells.ToArray();
                var separator = text[position++];
                if (separator == ',') continue;
                if (separator == '\r')
                {
                    if (position >= text.Length || text[position++] != '\n') throw Invalid();
                }
                else if (separator != '\n') throw Invalid();
                return cells.ToArray();

                void Append(char ch)
                {
                    if (field.Length >= limit) throw Invalid();
                    field.Append(ch);
                }
            }
        }
    }

    private static DomainValidationException Invalid() => new("csv", "The CSV format or limits are invalid.");
}
