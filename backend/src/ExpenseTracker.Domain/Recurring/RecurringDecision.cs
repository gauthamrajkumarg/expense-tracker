using System.Text.RegularExpressions;
using ExpenseTracker.Domain.Common;

namespace ExpenseTracker.Domain.Recurring;

public sealed record RecurringDecisionEvent(Guid Id, string State, string? DisplayName, string? Cadence,
    DateTimeOffset CreatedAt, long Version, string Action);

public sealed record RecurringDecision
{
    private static readonly Regex FingerprintPattern = new("^v1_[0-9a-f]{64}$", RegexOptions.CultureInvariant);
    private RecurringDecision(Guid id, OwnerKey ownerKey, string fingerprint, string state, string? displayName,
        string? correctedCadence, bool isActive, DateTimeOffset createdAt, DateTimeOffset updatedAt, long version,
        IReadOnlyList<RecurringDecisionEvent> events)
    {
        if (id == Guid.Empty || version < 1 || !FingerprintPattern.IsMatch(fingerprint))
            throw new DomainValidationException("fingerprint", "The recurring decision is invalid.");
        ArgumentNullException.ThrowIfNull(ownerKey);
        Validate(state, displayName, correctedCadence);
        Id = id; OwnerKey = ownerKey; Fingerprint = fingerprint; State = state;
        DisplayName = string.IsNullOrWhiteSpace(displayName) ? null : displayName.Trim();
        CorrectedCadence = correctedCadence; IsActive = isActive; CreatedAt = createdAt; UpdatedAt = updatedAt;
        Version = version; Events = Array.AsReadOnly(events.TakeLast(100).ToArray());
    }

    public Guid Id { get; }
    public OwnerKey OwnerKey { get; }
    public string Fingerprint { get; }
    public string State { get; }
    public string? DisplayName { get; }
    public string? CorrectedCadence { get; }
    public bool IsActive { get; }
    public DateTimeOffset CreatedAt { get; }
    public DateTimeOffset UpdatedAt { get; }
    public long Version { get; }
    public IReadOnlyList<RecurringDecisionEvent> Events { get; }

    public static void ValidateFingerprint(string fingerprint)
    {
        if (fingerprint is null || !FingerprintPattern.IsMatch(fingerprint))
            throw new DomainValidationException("fingerprint", "The recurring fingerprint is invalid.");
    }

    public static RecurringDecision Create(OwnerKey owner, string fingerprint, string state, string? displayName,
        string? correctedCadence, DateTimeOffset now)
    {
        ValidateFingerprint(fingerprint);
        Validate(state, displayName, correctedCadence);
        var id = Guid.NewGuid();
        return new(id, owner, fingerprint, state, displayName, correctedCadence, true, now, now, 1,
            [new(Guid.NewGuid(), state, NormalizeName(displayName), correctedCadence, now, 1, "created")]);
    }

    public RecurringDecision Update(string state, string? displayName, string? correctedCadence,
        long expectedVersion, DateTimeOffset now)
    {
        ResourceName.RequireVersion(expectedVersion, Version);
        Validate(state, displayName, correctedCadence);
        var next = checked(Version + 1);
        return new(Id, OwnerKey, Fingerprint, state, displayName, correctedCadence, true, CreatedAt, now, next,
            Events.Append(new(Guid.NewGuid(), state, NormalizeName(displayName), correctedCadence, now, next, "updated")).ToArray());
    }

    public RecurringDecision Reset(long expectedVersion, DateTimeOffset now)
    {
        ResourceName.RequireVersion(expectedVersion, Version);
        var next = checked(Version + 1);
        return new(Id, OwnerKey, Fingerprint, State, DisplayName, CorrectedCadence, false, CreatedAt, now, next,
            Events.Append(new(Guid.NewGuid(), State, DisplayName, CorrectedCadence, now, next, "reset")).ToArray());
    }

    private static void Validate(string state, string? displayName, string? cadence)
    {
        if (state is not ("confirmed" or "dismissed"))
            throw new DomainValidationException("state", "State must be confirmed or dismissed.");
        if (displayName?.Trim().Length > 200 || displayName?.Any(char.IsControl) == true)
            throw new DomainValidationException("displayName", "Display name must contain at most 200 characters without control characters.");
        if (cadence is not null) _ = RecurringCadence.Create(cadence);
    }

    private static string? NormalizeName(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public static RecurringDecision Rehydrate(Guid id, OwnerKey owner, string fingerprint, string state,
        string? displayName, string? correctedCadence, bool isActive, DateTimeOffset createdAt,
        DateTimeOffset updatedAt, long version, IReadOnlyList<RecurringDecisionEvent> events) =>
        new(id, owner, fingerprint, state, displayName, correctedCadence, isActive, createdAt, updatedAt, version, events);
}
