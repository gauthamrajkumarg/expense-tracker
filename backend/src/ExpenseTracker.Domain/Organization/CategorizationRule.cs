using ExpenseTracker.Domain.Categories;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Transactions;

namespace ExpenseTracker.Domain.Organization;

public sealed record CategorizationRule
{
    private CategorizationRule(Guid id, OwnerKey ownerKey, string name, string matchField,
        string matchText, string transactionType, Guid categoryId, int priority, bool isEnabled,
        DateTimeOffset createdAt, DateTimeOffset updatedAt, long version)
    {
        if (id == Guid.Empty || categoryId == Guid.Empty || version < 1)
            throw new DomainValidationException("rule", "The categorization rule is invalid.");
        ArgumentNullException.ThrowIfNull(ownerKey);
        if (matchField is not ("merchant" or "description"))
            throw new DomainValidationException("matchField", "Match field must be merchant or description.");
        FinancialTransaction.ValidateType(transactionType);
        if (priority is < 1 or > 1000)
            throw new DomainValidationException("priority", "Priority must be between 1 and 1000.");

        var trimmedMatchText = matchText?.Trim();
        if (string.IsNullOrEmpty(trimmedMatchText) || trimmedMatchText.Length > 200 || trimmedMatchText.Any(char.IsControl))
            throw new DomainValidationException("matchText", "Match text must contain between 1 and 200 characters without control characters.");

        Id = id;
        OwnerKey = ownerKey;
        Name = ResourceName.Validate(name);
        MatchField = matchField;
        MatchText = trimmedMatchText;
        NormalizedMatchText = TransactionText.Normalize(trimmedMatchText)!;
        TransactionType = transactionType;
        CategoryId = categoryId;
        Priority = priority;
        IsEnabled = isEnabled;
        CreatedAt = createdAt;
        UpdatedAt = updatedAt;
        Version = version;
    }

    public Guid Id { get; }
    public OwnerKey OwnerKey { get; }
    public string Name { get; }
    public string MatchField { get; }
    public string MatchText { get; }
    public string NormalizedMatchText { get; }
    public string TransactionType { get; }
    public Guid CategoryId { get; }
    public int Priority { get; }
    public bool IsEnabled { get; }
    public DateTimeOffset CreatedAt { get; }
    public DateTimeOffset UpdatedAt { get; }
    public long Version { get; }

    public static CategorizationRule Create(OwnerKey ownerKey, string name, string matchField,
        string matchText, string transactionType, Category category, int priority, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(ownerKey);
        ArgumentNullException.ThrowIfNull(category);
        if ((category.OwnerKey is not null && category.OwnerKey != ownerKey) || category.IsArchived || category.Type != transactionType)
            throw new DomainValidationException("categoryId", "An active compatible owned or system category is required.");
        return new(Guid.NewGuid(), ownerKey, name, matchField, matchText, transactionType,
            category.Id, priority, true, now, now, 1);
    }

    public bool Matches(FinancialTransaction transaction)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        if (!IsEnabled || transaction.OwnerKey != OwnerKey || transaction.TransactionType != TransactionType || transaction.IsDeleted)
            return false;
        var candidate = MatchField == "merchant"
            ? transaction.NormalizedMerchant
            : TransactionText.Normalize(transaction.Note);
        return candidate?.Contains(NormalizedMatchText, StringComparison.Ordinal) == true;
    }

    public CategorizationRule Update(string name, string matchField, string matchText,
        string transactionType, Category category, int priority, long expectedVersion, DateTimeOffset now)
    {
        ResourceName.RequireVersion(expectedVersion, Version);
        if ((category.OwnerKey is not null && category.OwnerKey != OwnerKey) || category.IsArchived || category.Type != transactionType)
            throw new DomainValidationException("categoryId", "An active compatible owned or system category is required.");
        return new(Id, OwnerKey, name, matchField, matchText, transactionType, category.Id,
            priority, IsEnabled, CreatedAt, now, checked(Version + 1));
    }

    public CategorizationRule Disable(long expectedVersion, DateTimeOffset now)
    {
        ResourceName.RequireVersion(expectedVersion, Version);
        return new(Id, OwnerKey, Name, MatchField, MatchText, TransactionType, CategoryId,
            Priority, false, CreatedAt, now, checked(Version + 1));
    }

    public static CategorizationRule Rehydrate(Guid id, OwnerKey ownerKey, string name,
        string matchField, string matchText, string transactionType, Guid categoryId, int priority,
        bool isEnabled, DateTimeOffset createdAt, DateTimeOffset updatedAt, long version) =>
        new(id, ownerKey, name, matchField, matchText, transactionType, categoryId, priority,
            isEnabled, createdAt, updatedAt, version);
}
