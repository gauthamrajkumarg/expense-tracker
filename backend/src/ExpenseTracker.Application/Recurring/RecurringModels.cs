namespace ExpenseTracker.Application.Recurring;

public sealed record RecurringEvidence(Guid TransactionId, DateOnly OccurredOn, decimal Amount, string Currency);

public sealed record RecurringCandidate(string Fingerprint, string DisplayName, string NormalizedMerchant,
    string Currency, string Cadence, int OccurrenceCount, int GapCount, int MatchingGapCount,
    DateOnly LastOccurrence, DateOnly NextExpectedDate, decimal MedianAmount, decimal MinimumAmount,
    decimal MaximumAmount, bool IsVariableAmount, string ConfidenceExplanation,
    IReadOnlyList<RecurringEvidence> Evidence);
