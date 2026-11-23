using System.Globalization;
using System.Text.Json.Serialization;
using ExpenseTracker.Application.Recurring;
using ExpenseTracker.Domain.Recurring;

namespace ExpenseTracker.Api.Contracts;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PutRecurringDecisionRequest(string State, string? DisplayName = null,
    string? CorrectedCadence = null, long? ExpectedVersion = null)
{
    public PutRecurringDecisionCommand ToCommand() => new(State, DisplayName, CorrectedCadence, ExpectedVersion);
}
public sealed record RecurringEvidenceResponse(Guid TransactionId, DateOnly OccurredOn, string Amount, string Currency);
public sealed record RecurringCandidateResponse(string Fingerprint, string DisplayName, string NormalizedMerchant,
    string Currency, string Cadence, int OccurrenceCount, int GapCount, int MatchingGapCount,
    DateOnly LastOccurrence, DateOnly NextExpectedDate, string MedianAmount, string MinimumAmount,
    string MaximumAmount, bool IsVariableAmount, string ConfidenceExplanation,
    IReadOnlyList<RecurringEvidenceResponse> Evidence, string DecisionState, long? DecisionVersion)
{
    public static RecurringCandidateResponse FromApplication(RecurringCandidateView view)
    {
        var value = view.Candidate;
        var nextExpectedDate = RecurringCadence.Create(view.Cadence).Next(value.LastOccurrence);
        return new(value.Fingerprint, view.DisplayName, value.NormalizedMerchant, value.Currency, view.Cadence,
            value.OccurrenceCount, value.GapCount, value.MatchingGapCount, value.LastOccurrence,
            nextExpectedDate, Text(value.MedianAmount), Text(value.MinimumAmount), Text(value.MaximumAmount),
            value.IsVariableAmount, value.ConfidenceExplanation,
            value.Evidence.Select(x => new RecurringEvidenceResponse(x.TransactionId, x.OccurredOn,
                Text(x.Amount), x.Currency)).ToArray(), view.DecisionState, view.DecisionVersion);
    }
    private static string Text(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);
}
public sealed record RecurringOverviewResponse(IReadOnlyList<RecurringCandidateResponse> Confirmed,
    IReadOnlyList<RecurringCandidateResponse> Likely, IReadOnlyList<RecurringCandidateResponse> Dismissed)
{
    public static RecurringOverviewResponse FromApplication(RecurringOverview value) => new(
        value.Confirmed.Select(RecurringCandidateResponse.FromApplication).ToArray(),
        value.Likely.Select(RecurringCandidateResponse.FromApplication).ToArray(),
        value.Dismissed.Select(RecurringCandidateResponse.FromApplication).ToArray());
}
public sealed record RecurringDecisionResponse(string Fingerprint, string State, string? DisplayName,
    string? CorrectedCadence, bool IsActive, long Version, int EventCount)
{
    public static RecurringDecisionResponse FromDomain(RecurringDecision value) => new(value.Fingerprint,
        value.State, value.DisplayName, value.CorrectedCadence, value.IsActive, value.Version, value.Events.Count);
}
