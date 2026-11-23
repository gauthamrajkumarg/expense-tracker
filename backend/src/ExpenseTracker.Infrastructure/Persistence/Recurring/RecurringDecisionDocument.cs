using ExpenseTracker.Domain.Recurring;
using ExpenseTracker.Infrastructure.Persistence.Ledger;
using MongoDB.Bson.Serialization.Attributes;

namespace ExpenseTracker.Infrastructure.Persistence.Recurring;

public sealed class RecurringDecisionDocument
{
    [BsonId] public required string Id { get; init; }
    [BsonElement("owner")] public required LedgerOwnerDocument Owner { get; init; }
    [BsonElement("fingerprint")] public required string Fingerprint { get; init; }
    [BsonElement("state")] public required string State { get; init; }
    [BsonElement("displayName"), BsonIgnoreIfNull] public string? DisplayName { get; init; }
    [BsonElement("correctedCadence"), BsonIgnoreIfNull] public string? CorrectedCadence { get; init; }
    [BsonElement("isActive")] public bool IsActive { get; init; }
    [BsonElement("createdAt"), BsonDateTimeOptions(Kind = DateTimeKind.Utc)] public DateTime CreatedAt { get; init; }
    [BsonElement("updatedAt"), BsonDateTimeOptions(Kind = DateTimeKind.Utc)] public DateTime UpdatedAt { get; init; }
    [BsonElement("version")] public long Version { get; init; }
    [BsonElement("events")] public IReadOnlyList<RecurringDecisionEventDocument> Events { get; init; } = [];

    public static RecurringDecisionDocument FromDomain(RecurringDecision value) => new()
    {
        Id = value.Id.ToString("D"),
        Owner = LedgerOwnerDocument.FromDomain(value.OwnerKey),
        Fingerprint = value.Fingerprint,
        State = value.State,
        DisplayName = value.DisplayName,
        CorrectedCadence = value.CorrectedCadence,
        IsActive = value.IsActive,
        CreatedAt = value.CreatedAt.UtcDateTime,
        UpdatedAt = value.UpdatedAt.UtcDateTime,
        Version = value.Version,
        Events = value.Events.Select(RecurringDecisionEventDocument.FromDomain).ToArray()
    };

    public RecurringDecision ToDomain() => RecurringDecision.Rehydrate(Guid.Parse(Id), Owner.ToDomain(), Fingerprint,
        State, DisplayName, CorrectedCadence, IsActive, new(CreatedAt, TimeSpan.Zero), new(UpdatedAt, TimeSpan.Zero),
        Version, Events.Select(x => x.ToDomain()).ToArray());
}

public sealed class RecurringDecisionEventDocument
{
    [BsonElement("id")] public required string Id { get; init; }
    [BsonElement("state")] public required string State { get; init; }
    [BsonElement("displayName"), BsonIgnoreIfNull] public string? DisplayName { get; init; }
    [BsonElement("cadence"), BsonIgnoreIfNull] public string? Cadence { get; init; }
    [BsonElement("createdAt"), BsonDateTimeOptions(Kind = DateTimeKind.Utc)] public DateTime CreatedAt { get; init; }
    [BsonElement("version")] public long Version { get; init; }
    [BsonElement("action")] public required string Action { get; init; }
    public static RecurringDecisionEventDocument FromDomain(RecurringDecisionEvent value) => new()
    {
        Id = value.Id.ToString("D"),
        State = value.State,
        DisplayName = value.DisplayName,
        Cadence = value.Cadence,
        CreatedAt = value.CreatedAt.UtcDateTime,
        Version = value.Version,
        Action = value.Action
    };
    public RecurringDecisionEvent ToDomain() => new(Guid.Parse(Id), State, DisplayName, Cadence,
        new(CreatedAt, TimeSpan.Zero), Version, Action);
}
