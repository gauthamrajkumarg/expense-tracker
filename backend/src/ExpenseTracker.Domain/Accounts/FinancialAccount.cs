using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Money;

namespace ExpenseTracker.Domain.Accounts;

public sealed record FinancialAccount
{
    private FinancialAccount(Guid id, OwnerKey ownerKey, string name, string type, CurrencyCode currency,
        MoneyAmount openingBalance, bool isArchived, DateTimeOffset createdAt, DateTimeOffset updatedAt, long version)
    {
        if (id == Guid.Empty || version < 1) throw new DomainValidationException("account", "The account is invalid.");
        ArgumentNullException.ThrowIfNull(ownerKey);
        ArgumentNullException.ThrowIfNull(currency);
        ArgumentNullException.ThrowIfNull(openingBalance);
        if (type is not ("cash" or "bank")) throw new DomainValidationException("type", "Account type must be cash or bank.");
        Id = id;
        OwnerKey = ownerKey;
        Name = ResourceName.Validate(name);
        Type = type;
        Currency = currency;
        OpeningBalance = openingBalance;
        IsArchived = isArchived;
        CreatedAt = createdAt;
        UpdatedAt = updatedAt;
        Version = version;
    }

    public Guid Id { get; }
    public OwnerKey OwnerKey { get; }
    public string Name { get; }
    public string NormalizedName => ResourceName.Normalize(Name);
    public string Type { get; }
    public CurrencyCode Currency { get; }
    public MoneyAmount OpeningBalance { get; }
    public bool IsArchived { get; }
    public string Status => IsArchived ? "archived" : "active";
    public DateTimeOffset CreatedAt { get; }
    public DateTimeOffset UpdatedAt { get; }
    public long Version { get; }

    public static FinancialAccount Create(OwnerKey ownerKey, string name, string type, CurrencyCode currency,
        MoneyAmount openingBalance, DateTimeOffset now) =>
        new(Guid.NewGuid(), ownerKey, name, type, currency, openingBalance, false, now, now, 1);

    public FinancialAccount Update(string name, long expectedVersion, DateTimeOffset now)
    {
        RequireMutable(expectedVersion);
        return new(Id, OwnerKey, name, Type, Currency, OpeningBalance, false, CreatedAt, now, checked(Version + 1));
    }

    public FinancialAccount Archive(long expectedVersion, DateTimeOffset now)
    {
        RequireMutable(expectedVersion);
        return new(Id, OwnerKey, Name, Type, Currency, OpeningBalance, true, CreatedAt, now, checked(Version + 1));
    }

    private void RequireMutable(long expectedVersion)
    {
        ResourceName.RequireVersion(expectedVersion, Version);
        if (IsArchived) throw new LedgerConflictException("The account is archived.");
    }

    public static FinancialAccount Rehydrate(Guid id, OwnerKey ownerKey, string name, string type, CurrencyCode currency,
        MoneyAmount openingBalance, bool isArchived, DateTimeOffset createdAt, DateTimeOffset updatedAt, long version) =>
        new(id, ownerKey, name, type, currency, openingBalance, isArchived, createdAt, updatedAt, version);
}
