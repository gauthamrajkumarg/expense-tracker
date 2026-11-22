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
        string categoryAssignmentSource = TransactionAssignmentSource.Manual, Guid? appliedRuleId = null,
        bool isTaxDeductible = false, bool isReimbursable = false,
        IReadOnlyList<ClassificationCorrection>? corrections = null)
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
        if (!TransactionAssignmentSource.IsValid(categoryAssignmentSource)
            || (categoryAssignmentSource == TransactionAssignmentSource.Rule && !appliedRuleId.HasValue)
            || (categoryAssignmentSource != TransactionAssignmentSource.Rule && appliedRuleId.HasValue))
            throw new DomainValidationException("categoryAssignmentSource", "Category assignment provenance is invalid.");
        if (categoryAssignmentSource == TransactionAssignmentSource.Uncategorized && !IsSystemFallback(categoryId, transactionType))
            throw new DomainValidationException("categoryAssignmentSource", "Uncategorized transactions must use the matching system fallback category.");
        Id = id; OwnerKey = ownerKey; AccountId = accountId; CategoryId = categoryId; TransactionType = transactionType;
        Amount = amount; Currency = currency; OccurredOn = occurredOn; Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        IsDeleted = isDeleted; CreatedAt = createdAt; UpdatedAt = updatedAt; Version = version;
        Merchant = string.IsNullOrWhiteSpace(merchant) ? null : merchant.Trim();
        CategoryAssignmentSource = categoryAssignmentSource;
        AppliedRuleId = appliedRuleId;
        IsTaxDeductible = isTaxDeductible;
        IsReimbursable = isReimbursable;
        Corrections = Array.AsReadOnly((corrections ?? []).TakeLast(100).ToArray());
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
    public bool IsTaxDeductible { get; }
    public bool IsReimbursable { get; }
    public IReadOnlyList<ClassificationCorrection> Corrections { get; }
    public bool IsDeleted { get; }
    public DateTimeOffset CreatedAt { get; }
    public DateTimeOffset UpdatedAt { get; }
    public long Version { get; }

    public static FinancialTransaction Create(OwnerKey owner, FinancialAccount account, Category category,
        string transactionType, MoneyAmount amount, DateOnly occurredOn, string? note, DateTimeOffset now,
        string? merchant = null, string assignmentSource = TransactionAssignmentSource.Manual,
        Guid? appliedRuleId = null)
    {
        ValidateReferences(owner, account, category, transactionType);
        return new(Guid.NewGuid(), owner, account.Id, category.Id, transactionType, amount, account.Currency,
            occurredOn, note, false, now, now, 1, merchant, assignmentSource, appliedRuleId);
    }

    public FinancialTransaction Update(FinancialAccount account, Category category, string transactionType,
        MoneyAmount amount, DateOnly occurredOn, string? note, long expectedVersion, DateTimeOffset now, string? merchant = null)
    {
        RequireMutable(expectedVersion);
        ValidateReferences(OwnerKey, account, category, transactionType,
            allowArchivedAccount: account.Id == AccountId,
            allowArchivedCategory: category.Id == CategoryId);
        return new(Id, OwnerKey, account.Id, category.Id, transactionType, amount, account.Currency, occurredOn,
            note, false, CreatedAt, now, checked(Version + 1), merchant, TransactionAssignmentSource.Manual, null,
            IsTaxDeductible, IsReimbursable, Corrections);
    }

    public FinancialTransaction AssignCategory(Category category, Guid ruleId, long expectedVersion, DateTimeOffset now)
        => ApplyClassification(category, IsTaxDeductible, IsReimbursable, TransactionAssignmentSource.Rule,
            ruleId, "rule_applied", null, expectedVersion, now);

    public FinancialTransaction ApplyClassification(Category category, bool isTaxDeductible, bool isReimbursable,
        string source, Guid? appliedRuleId, string reasonCode, string? note, long expectedVersion,
        DateTimeOffset now, Guid? reversesCorrectionId = null)
    {
        RequireMutable(expectedVersion);
        if ((!category.IsSystem && category.OwnerKey != OwnerKey) || category.IsArchived || category.Type != TransactionType)
            throw new DomainValidationException("categoryId", "An active category of the transaction type is required.");
        if (source is not (TransactionAssignmentSource.Manual or TransactionAssignmentSource.Rule))
            throw new DomainValidationException("categoryAssignmentSource", "A correction must be manual or rule based.");
        if (source == TransactionAssignmentSource.Rule)
        {
            if (!appliedRuleId.HasValue || appliedRuleId == Guid.Empty)
                throw new DomainValidationException("ruleId", "A rule UUID is required.");
            if (TransactionAssignmentSource.IsProtected(CategoryAssignmentSource))
                throw new LedgerConflictException("Manual and imported classifications are protected from rules.");
        }
        else if (appliedRuleId.HasValue)
            throw new DomainValidationException("ruleId", "Manual classifications cannot retain a rule UUID.");

        var correction = ClassificationCorrection.Create(this, category.Id, isTaxDeductible, isReimbursable,
            source, appliedRuleId, reasonCode, note, now, reversesCorrectionId);
        var history = Corrections.Append(correction).TakeLast(100).ToArray();
        return new(Id, OwnerKey, AccountId, category.Id, TransactionType, Amount, Currency, OccurredOn, Note,
            false, CreatedAt, now, checked(Version + 1), Merchant, source, appliedRuleId,
            isTaxDeductible, isReimbursable, history);
    }

    public FinancialTransaction Delete(long expectedVersion, DateTimeOffset now)
    {
        RequireMutable(expectedVersion);
        return new(Id, OwnerKey, AccountId, CategoryId, TransactionType, Amount, Currency, OccurredOn, Note, true,
            CreatedAt, now, checked(Version + 1), Merchant, CategoryAssignmentSource, AppliedRuleId,
            IsTaxDeductible, IsReimbursable, Corrections);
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

    private static bool IsSystemFallback(Guid categoryId, string transactionType)
    {
        var expectedId = transactionType == "income"
            ? Guid.Parse("00000000-0000-0000-0000-000000000003")
            : Guid.Parse("00000000-0000-0000-0000-000000000004");
        return categoryId == expectedId;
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
        string categoryAssignmentSource, Guid? appliedRuleId,
        bool isTaxDeductible = false, bool isReimbursable = false,
        IReadOnlyList<ClassificationCorrection>? corrections = null) =>
        new(id, owner, accountId, categoryId, type, amount, currency, occurredOn, note, isDeleted, createdAt,
            updatedAt, version, merchant, categoryAssignmentSource, appliedRuleId,
            isTaxDeductible, isReimbursable, corrections);
}
