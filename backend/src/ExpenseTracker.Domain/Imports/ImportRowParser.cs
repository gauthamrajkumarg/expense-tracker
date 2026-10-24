using System.Globalization;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Money;

namespace ExpenseTracker.Domain.Imports;

public static class ImportRowParser
{
    public static IReadOnlyList<ParsedImportRow> Parse(CsvStatement statement, ImportMapping mapping, string accountCurrency)
    {
        ValidateMapping(statement, mapping);
        var currency = CurrencyCode.Create(accountCurrency).Value;
        return Array.AsReadOnly(statement.Rows.Select(row => ParseRow(row, mapping, currency)).ToArray());
    }

    private static ParsedImportRow ParseRow(CsvStatementRow row, ImportMapping mapping, string accountCurrency)
    {
        string? Cell(int? column) => column.HasValue ? row.Cells[column.Value] : null;
        var original = new ImportOriginalFields(row.Cells[mapping.DateColumn], Cell(mapping.AmountColumn), Cell(mapping.DebitColumn),
            Cell(mapping.CreditColumn), Cell(mapping.CurrencyColumn), Cell(mapping.MerchantColumn), Cell(mapping.CategoryColumn),
            Cell(mapping.ExternalIdColumn), Cell(mapping.NoteColumn));
        var issues = new List<ImportRowIssue>();
        if (!DateOnly.TryParseExact(original.Date, mapping.DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            || date == default) issues.Add(new("date_invalid", "date"));
        var currency = accountCurrency;
        if (mapping.CurrencyColumn.HasValue)
        {
            try
            {
                currency = CurrencyCode.Create(original.Currency!).Value;
                if (currency != accountCurrency) issues.Add(new("currency_mismatch", "currency"));
            }
            catch (DomainValidationException) { issues.Add(new("currency_invalid", "currency")); }
        }
        decimal amount = 0;
        var type = "expense";
        if (mapping.AmountMode == ImportAmountMode.DebitCredit)
        {
            var debitPresent = !string.IsNullOrWhiteSpace(original.Debit);
            var creditPresent = !string.IsNullOrWhiteSpace(original.Credit);
            if (debitPresent == creditPresent || !TryAmount(debitPresent ? original.Debit! : original.Credit!, mapping.NumberConvention, out amount) || amount <= 0)
                issues.Add(new("amount_invalid", "amount"));
            type = debitPresent ? "expense" : "income";
        }
        else
        {
            if (!TryAmount(original.Amount!, mapping.NumberConvention, out amount) || amount == 0)
                issues.Add(new("amount_invalid", "amount"));
            type = (amount > 0) == (mapping.AmountMode == ImportAmountMode.SignedPositiveIncome) ? "income" : "expense";
            amount = Math.Abs(amount);
        }
        if (original.Merchant?.Length > 200 || original.Merchant?.Any(char.IsControl) == true) issues.Add(new("merchant_invalid", "merchant"));
        if (original.Note?.Length > 1000) issues.Add(new("note_invalid", "note"));
        return new(row.RowNumber, original, issues.Count == 0 ? new(date, type, amount, currency, original.Merchant) : null, issues.AsReadOnly());
    }

    private static bool TryAmount(string source, ImportNumberConvention convention, out decimal amount)
    {
        amount = 0;
        // Bound numeric work independently of the larger CSV text-cell cap.
        if (source.Length is 0 or > 100) return false;
        var german = convention == ImportNumberConvention.DeDeGrouping;
        var decimalSeparator = german ? ',' : '.';
        var groupSeparator = german ? '.' : ',';
        var value = source;
        var unsigned = value.StartsWith('-') || value.StartsWith('+') ? value[1..] : value;
        var parts = unsigned.Split(decimalSeparator);
        if (parts.Length > 2 || parts[0].Length == 0 || (parts.Length == 2 && (parts[1].Length == 0 || !parts[1].All(char.IsAsciiDigit)))) return false;
        var whole = parts[0];
        if (whole.Contains(groupSeparator))
        {
            if (convention == ImportNumberConvention.InvariantDecimal) return false;
            var groups = whole.Split(groupSeparator);
            if (groups[0].Length is < 1 or > 3 || !groups[0].All(char.IsAsciiDigit)
                || groups.Skip(1).Any(group => group.Length != 3 || !group.All(char.IsAsciiDigit))) return false;
        }
        else if (!whole.All(char.IsAsciiDigit)) return false;
        value = value.Replace(groupSeparator.ToString(), "", StringComparison.Ordinal).Replace(decimalSeparator, '.');
        if (!decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out amount)) return false;
        // TryParse rounds excessive fractional precision: require exact canonical equality.
        return Canonical(value) == Canonical(amount.ToString("0.############################", CultureInfo.InvariantCulture));
    }

    private static string Canonical(string value)
    {
        var negative = value.StartsWith('-');
        if (value.StartsWith('-') || value.StartsWith('+')) value = value[1..];
        var parts = value.Split('.', 2);
        var whole = parts[0].TrimStart('0');
        if (whole.Length == 0) whole = "0";
        var fraction = parts.Length == 2 ? parts[1].TrimEnd('0') : "";
        return (negative && (whole != "0" || fraction.Length > 0) ? "-" : "") + whole + (fraction.Length == 0 ? "" : "." + fraction);
    }

    private static void ValidateMapping(CsvStatement statement, ImportMapping mapping)
    {
        var columns = new int?[] { mapping.DateColumn, mapping.AmountColumn, mapping.DebitColumn, mapping.CreditColumn,
            mapping.CurrencyColumn, mapping.MerchantColumn, mapping.CategoryColumn, mapping.ExternalIdColumn, mapping.NoteColumn };
        if (mapping.DateFormat is not ("yyyy-MM-dd" or "dd/MM/yyyy" or "MM/dd/yyyy")
            || !Enum.IsDefined(mapping.NumberConvention) || !Enum.IsDefined(mapping.AmountMode)
            || columns.Any(column => column.HasValue && (column.Value < 0 || column.Value >= statement.Headers.Count))
            || (mapping.AmountMode == ImportAmountMode.DebitCredit
                ? !mapping.DebitColumn.HasValue || !mapping.CreditColumn.HasValue || mapping.DebitColumn == mapping.CreditColumn || mapping.AmountColumn.HasValue
                : !mapping.AmountColumn.HasValue || mapping.DebitColumn.HasValue || mapping.CreditColumn.HasValue))
            throw new DomainValidationException("mapping", "Choose valid column indexes and explicit parsing rules.");
    }
}
