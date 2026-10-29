using ExpenseTracker.Domain.Common;

namespace ExpenseTracker.Domain.Planning;

public sealed record MonthlyBudget
{
    private MonthlyBudget(Guid id, string month, string amount, string currency, DateTimeOffset createdAt, DateTimeOffset updatedAt, long version)
    {
        if (id == Guid.Empty || version < 1) throw new DomainValidationException("budget", "The budget is invalid.");
        if (!decimal.TryParse(amount, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var parsed) || parsed <= 0)
            throw new DomainValidationException("amount", "Budget amount must be positive.");
        _ = DateOnly.ParseExact(month + "-01", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        Id = id; Month = month; Amount = amount; Currency = currency; CreatedAt = createdAt; UpdatedAt = updatedAt; Version = version;
    }
    public Guid Id { get; }
    public string Month { get; }
    public string Amount { get; }
    public string Currency { get; }
    public DateTimeOffset CreatedAt { get; }
    public DateTimeOffset UpdatedAt { get; }
    public long Version { get; }
    public static MonthlyBudget Create(Guid id, string month, string amount, DateTimeOffset now, string currency = "THB") => new(id, month, amount, currency, now, now, 1);
    public static MonthlyBudget Rehydrate(Guid id, string month, string amount, string currency, DateTimeOffset createdAt, DateTimeOffset updatedAt, long version) =>
        new(id, month, amount, currency, createdAt, updatedAt, version);
    public MonthlyBudget Update(string amount, long expectedVersion, DateTimeOffset now)
    {
        if (expectedVersion != Version) throw new LedgerConflictException("The budget changed.");
        return new(Id, Month, amount, Currency, CreatedAt, now, checked(Version + 1));
    }
}
