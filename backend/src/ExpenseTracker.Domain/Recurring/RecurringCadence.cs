using ExpenseTracker.Domain.Common;

namespace ExpenseTracker.Domain.Recurring;

public sealed record RecurringCadence
{
    public const string Weekly = "weekly";
    public const string Monthly = "monthly";
    public const string Quarterly = "quarterly";
    public const string Yearly = "yearly";

    private RecurringCadence(string value, int minimumDays, int maximumDays)
    {
        Value = value;
        MinimumDays = minimumDays;
        MaximumDays = maximumDays;
    }

    public string Value { get; }
    public int MinimumDays { get; }
    public int MaximumDays { get; }
    public bool Contains(int calendarDays) => calendarDays >= MinimumDays && calendarDays <= MaximumDays;
    public DateOnly Next(DateOnly date) => Value switch
    {
        Weekly => date.AddDays(7),
        Monthly => date.AddMonths(1),
        Quarterly => date.AddMonths(3),
        Yearly => date.AddYears(1),
        _ => throw new InvalidOperationException()
    };

    public static IReadOnlyList<RecurringCadence> All { get; } =
    [
        new(Weekly, 6, 8), new(Monthly, 26, 35), new(Quarterly, 80, 100), new(Yearly, 350, 380)
    ];

    public static RecurringCadence Create(string value) => All.FirstOrDefault(x => x.Value == value) ??
        throw new DomainValidationException("cadence", "Cadence must be weekly, monthly, quarterly, or yearly.");

    public override string ToString() => Value;
}
