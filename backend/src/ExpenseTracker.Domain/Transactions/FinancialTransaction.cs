using ExpenseTracker.Domain.Accounts;
using ExpenseTracker.Domain.Categories;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Money;

namespace ExpenseTracker.Domain.Transactions;

public sealed record FinancialTransaction
{
    private FinancialTransaction(Guid id, OwnerKey ownerKey, Guid accountId, Guid categoryId, string transactionType,
        MoneyAmount amount, CurrencyCode currency, DateOnly occurredOn, string? note, bool isDeleted,
        DateTimeOffset createdAt, DateTimeOffset updatedAt, long version, string? merchant = null,
        string categoryAssignmentSource = "manual", Guid? appliedRuleId = null)
    {
        if (id == Guid.Empty || accountId == Guid.Empty || categoryId == Guid.Empty || version < 1)
            throw new DomainValidationException("transaction", "The transaction is invalid.");
        ArgumentNullException.ThrowIfNull(ownerKey);
        ArgumentNullException.ThrowIfNull(amount);
        ArgumentNullException.ThrowIfNull(currency);
        ValidateType(transactionType);
        if (amount.Value <= 0) throw new DomainValidationException("amount", "Amount must be positive.");
        if (occurredOn == default) throw new DomainValidationException("occurredOn", "A calendar date is required.");
        if (note?.Length > 1000) throw new DomainValidationException("note", "Note must contain at most 1000 characters.");
        if (merchant?.Length > 200 || merchant?.Any(char.IsControl) == true)
            throw new DomainValidationException("merchant", "Merchant must contain at most 200 characters without control characters.");
        if (categoryAssignmentSource is not ("manual" or "import" or "rule")
            || (categoryAssignmentSource == "rule" && !appliedRuleId.HasValue)
            || (categoryAssignmentSource == "import" && appliedRuleId.HasValue))
            throw new DomainValidationException("categoryAssignmentSource", "Category assignment provenance is invalid.");
        Id = id; OwnerKey = ownerKey; AccountId = accountId; CategoryId = categoryId; TransactionType = transactionType;
        Amount = amount; Currency = currency; OccurredOn = occurredOn; Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        IsDeleted = isDeleted; CreatedAt = createdAt; UpdatedAt = updatedAt; Version = version;
        Merchant = string.IsNullOrWhiteSpace(merchant) ? null : merchant.Trim();
        CategoryAssignmentSource = categoryAssignmentSource;
        AppliedRuleId = appliedRuleId;
    }

    public Guid Id { get; }
    public OwnerKey OwnerKey { get; }
    public Guid AccountId { get; }
    public Guid CategoryId { get; }
    public string TransactionType { get; }
    public MoneyAmount Amount { get; }
    public CurrencyCode Currency { get; }
    public DateOnly OccurredOn { get; }
    public string? Note { get; }
    public string? Merchant { get; }
    public string? NormalizedMerchant => TransactionText.Normalize(Merchant);
    public string CategoryAssignmentSource { get; }
    public Guid? AppliedRuleId { get; }
    public bool IsDeleted { get; }
    public DateTimeOffset CreatedAt { get; }
    public DateTimeOffset UpdatedAt { get; }
    public long Version { get; }

    public static FinancialTransaction Create(OwnerKey owner, FinancialAccount account, Category category,
        string transactionType, MoneyAmount amount, DateOnly occurredOn, string? note, DateTimeOffset now,
        string? merchant = null, string assignmentSource = "manual")
    {
        ValidateReferences(owner, account, category, transactionType);
        return new(Guid.NewGuid(), owner, account.Id, category.Id, transactionType, amount, account.Currency,
            occurredOn, note, false, now, now, 1, merchant, assignmentSource);
    }

    public FinancialTransaction Update(FinancialAccount account, Category category, string transactionType,
        MoneyAmount amount, DateOnly occurredOn, string? note, long expectedVersion, DateTimeOffset now, string? merchant = null)
    {
        RequireMutable(expectedVersion);
        ValidateReferences(OwnerKey, account, category, transactionType,
            allowArchivedAccount: account.Id == AccountId,
            allowArchivedCategory: category.Id == CategoryId);
        return new(Id, OwnerKey, account.Id, category.Id, transactionType, amount, account.Currency, occurredOn,
            note, false, CreatedAt, now, checked(Version + 1), merchant, "manual", AppliedRuleId);
    }

    public FinancialTransaction AssignCategory(Category category, Guid ruleId, long expectedVersion, DateTimeOffset now)
    {
        RequireMutable(expectedVersion);
        if (ruleId == Guid.Empty) throw new DomainValidationException("ruleId", "A rule UUID is required.");
        if ((!category.IsSystem && category.OwnerKey != OwnerKey) || category.IsArchived || category.Type != TransactionType)
            throw new DomainValidationException("categoryId", "An active category of the transaction type is required.");
        return new(Id, OwnerKey, AccountId, category.Id, TransactionType, Amount, Currency, OccurredOn, Note,
            false, CreatedAt, now, checked(Version + 1), Merchant, "rule", ruleId);
    }

    public FinancialTransaction Delete(long expectedVersion, DateTimeOffset now)
    {
        RequireMutable(expectedVersion);
        return new(Id, OwnerKey, AccountId, CategoryId, TransactionType, Amount, Currency, OccurredOn, Note, true,
            CreatedAt, now, checked(Version + 1), Merchant, CategoryAssignmentSource, AppliedRuleId);
    }

    public static void ValidateType(string transactionType)
    {
        if (transactionType is not ("income" or "expense"))
            throw new DomainValidationException("transactionType", "Transaction type must be income or expense.");
    }

    private static void ValidateReferences(OwnerKey owner, FinancialAccount account, Category category, string type,
        bool allowArchivedAccount = false, bool allowArchivedCategory = false)
    {
        ValidateType(type);
        if (account.OwnerKey != owner || (account.IsArchived && !allowArchivedAccount))
            throw new DomainValidationException("accountId", "An active owned account is required.");
        if ((!category.IsSystem && category.OwnerKey != owner)
            || (category.IsArchived && !allowArchivedCategory) || category.Type != type)
            throw new DomainValidationException("categoryId", "An active category of the selected transaction type is required.");
    }

    private void RequireMutable(long version)
    {
        ResourceName.RequireVersion(version, Version);
        if (IsDeleted) throw new LedgerConflictException("The transaction is deleted.");
    }

    public static FinancialTransaction Rehydrate(Guid id, OwnerKey owner, Guid accountId, Guid categoryId, string type,
        MoneyAmount amount, CurrencyCode currency, DateOnly occurredOn, string? note, bool isDeleted,
        DateTimeOffset createdAt, DateTimeOffset updatedAt, long version, string? merchant = null) =>
        new(id, owner, accountId, categoryId, type, amount, currency, occurredOn, note, isDeleted, createdAt,
            updatedAt, version, merchant);

    public static FinancialTransaction Rehydrate(Guid id, OwnerKey owner, Guid accountId, Guid categoryId, string type,
        MoneyAmount amount, CurrencyCode currency, DateOnly occurredOn, string? note, bool isDeleted,
        DateTimeOffset createdAt, DateTimeOffset updatedAt, long version, string? merchant,
        string categoryAssignmentSource, Guid? appliedRuleId) =>
        new(id, owner, accountId, categoryId, type, amount, currency, occurredOn, note, isDeleted, createdAt,
            updatedAt, version, merchant, categoryAssignmentSource, appliedRuleId);
}
