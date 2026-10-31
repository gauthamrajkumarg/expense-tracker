namespace ExpenseTracker.Domain.Imports;

public enum ImportNumberConvention { InvariantDecimal, EnUsGrouping, EnGbGrouping, DeDeGrouping }
public enum ImportAmountMode { SignedPositiveIncome, SignedPositiveExpense, DebitCredit }
public sealed record ImportMapping(int DateColumn, string DateFormat, ImportNumberConvention NumberConvention,
    ImportAmountMode AmountMode, int? AmountColumn = null, int? DebitColumn = null, int? CreditColumn = null,
    int? CurrencyColumn = null, int? MerchantColumn = null, int? CategoryColumn = null, int? ExternalIdColumn = null, int? NoteColumn = null);
public sealed record ImportFinancialData(DateOnly OccurredOn, string TransactionType, decimal Amount, string Currency, string? Merchant);
public sealed record ImportOriginalFields(string Date, string? Amount, string? Debit, string? Credit,
    string? Currency, string? Merchant, string? Category, string? ExternalId, string? Note);
public sealed record ImportRowIssue(string Code, string Field);
public sealed record ParsedImportRow(int RowNumber, ImportOriginalFields Original, ImportFinancialData? Financial,
    IReadOnlyList<ImportRowIssue> Issues);
