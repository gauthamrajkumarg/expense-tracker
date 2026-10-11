namespace ExpenseTracker.Domain.Common;

public sealed class LedgerConflictException(string message) : Exception(message);
