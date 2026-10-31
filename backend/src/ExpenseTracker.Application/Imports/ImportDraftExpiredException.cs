namespace ExpenseTracker.Application.Imports;

public sealed class ImportDraftExpiredException : Exception
{
    public ImportDraftExpiredException() : base("The import draft has expired.") { }
}
