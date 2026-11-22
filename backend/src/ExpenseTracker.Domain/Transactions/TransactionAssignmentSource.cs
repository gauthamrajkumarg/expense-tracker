namespace ExpenseTracker.Domain.Transactions;

public static class TransactionAssignmentSource
{
    public const string Manual = "manual";
    public const string Import = "import";
    public const string Uncategorized = "uncategorized";
    public const string Rule = "rule";

    public static bool IsValid(string value) => value is Manual or Import or Uncategorized or Rule;
    public static bool IsProtected(string value) => value is Manual or Import;
}
