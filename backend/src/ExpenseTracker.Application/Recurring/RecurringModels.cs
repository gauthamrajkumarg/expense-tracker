namespace ExpenseTracker.Application.Recurring;

public sealed record RecurringEvidence(Guid TransactionId, DateOnly OccurredOn, decimal Amount, string Currency);

public sealed record RecurringCandidate(string Fingerprint, string DisplayName, string NormalizedMerchant,
    string Currency, string Cadence, int OccurrenceCount, int GapCount, int MatchingGapCount,
    DateOnly LastOccurrence, DateOnly NextExpectedDate, decimal MedianAmount, decimal MinimumAmount,
    decimal MaximumAmount, bool IsVariableAmount, string ConfidenceExplanation,
    IReadOnlyList<RecurringEvidence> Evidence);

public sealed record PutRecurringDecisionCommand(string State, string? DisplayName,
    string? CorrectedCadence, long? ExpectedVersion);

public sealed record RecurringCandidateView(RecurringCandidate Candidate, string DisplayName, string Cadence,
    string DecisionState, long? DecisionVersion);

public sealed record RecurringOverview(IReadOnlyList<RecurringCandidateView> Confirmed,
    IReadOnlyList<RecurringCandidateView> Likely, IReadOnlyList<RecurringCandidateView> Dismissed);

public sealed class RecurringCapacityExceededException() :
    Exception("Recurring analysis supports at most 5000 transactions.");
