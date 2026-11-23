using System.Globalization;
using ExpenseTracker.Domain.Money;
using ExpenseTracker.Domain.Transactions;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace ExpenseTracker.Infrastructure.Persistence.Ledger;

public sealed class TransactionDocument
{
    [BsonId] public required string Id { get; init; }
    [BsonElement("owner")] public required LedgerOwnerDocument Owner { get; init; }
    [BsonElement("accountId")] public required string AccountId { get; init; }
    [BsonElement("categoryId")] public required string CategoryId { get; init; }
    [BsonElement("transactionType")] public required string TransactionType { get; init; }
    [BsonElement("amount"), BsonRepresentation(BsonType.Decimal128)] public decimal Amount { get; init; }
    [BsonElement("currency")] public required string Currency { get; init; }
    [BsonElement("occurredOn")] public required string OccurredOn { get; init; }
    [BsonElement("note")] public string? Note { get; init; }
    [BsonElement("merchant")] public string? Merchant { get; init; }
    [BsonElement("normalizedMerchant")] public string? NormalizedMerchant { get; init; }
    [BsonElement("normalizedNote")] public string? NormalizedNote { get; init; }
    [BsonElement("categoryAssignmentSource")] public string CategoryAssignmentSource { get; init; } = "manual";
    [BsonElement("appliedRuleId"), BsonIgnoreIfNull] public string? AppliedRuleId { get; init; }
    [BsonElement("isTaxDeductible")] public bool IsTaxDeductible { get; init; }
    [BsonElement("isReimbursable")] public bool IsReimbursable { get; init; }
    [BsonElement("classificationCorrections")] public IReadOnlyList<ClassificationCorrectionDocument> ClassificationCorrections { get; init; } = [];
    [BsonElement("isDeleted")] public bool IsDeleted { get; init; }
    [BsonElement("createdAt"), BsonDateTimeOptions(Kind = DateTimeKind.Utc)] public DateTime CreatedAt { get; init; }
    [BsonElement("updatedAt"), BsonDateTimeOptions(Kind = DateTimeKind.Utc)] public DateTime UpdatedAt { get; init; }
    [BsonElement("version")] public long Version { get; init; }

    public static TransactionDocument FromDomain(FinancialTransaction transaction) => new()
    {
        Id = transaction.Id.ToString("D"),
        Owner = LedgerOwnerDocument.FromDomain(transaction.OwnerKey),
        AccountId = transaction.AccountId.ToString("D"),
        CategoryId = transaction.CategoryId.ToString("D"),
        TransactionType = transaction.TransactionType,
        Amount = transaction.Amount.Value,
        Currency = transaction.Currency.Value,
        OccurredOn = transaction.OccurredOn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        Note = transaction.Note,
        Merchant = transaction.Merchant,
        NormalizedMerchant = transaction.NormalizedMerchant,
        NormalizedNote = TransactionText.Normalize(transaction.Note),
        CategoryAssignmentSource = transaction.CategoryAssignmentSource,
        AppliedRuleId = transaction.AppliedRuleId?.ToString("D"),
        IsTaxDeductible = transaction.IsTaxDeductible,
        IsReimbursable = transaction.IsReimbursable,
        ClassificationCorrections = transaction.Corrections.Select(ClassificationCorrectionDocument.FromDomain).ToArray(),
        IsDeleted = transaction.IsDeleted,
        CreatedAt = transaction.CreatedAt.UtcDateTime,
        UpdatedAt = transaction.UpdatedAt.UtcDateTime,
        Version = transaction.Version
    };

    public FinancialTransaction ToDomain() => FinancialTransaction.Rehydrate(Guid.Parse(Id), Owner.ToDomain(),
        Guid.Parse(AccountId), Guid.Parse(CategoryId), TransactionType, MoneyAmount.Create(Amount), CurrencyCode.Create(Currency),
        DateOnly.ParseExact(OccurredOn, "yyyy-MM-dd", CultureInfo.InvariantCulture), Note, IsDeleted,
        new DateTimeOffset(CreatedAt, TimeSpan.Zero), new DateTimeOffset(UpdatedAt, TimeSpan.Zero), Version, Merchant,
        CategoryAssignmentSource, AppliedRuleId is null ? null : Guid.Parse(AppliedRuleId),
        IsTaxDeductible, IsReimbursable, ClassificationCorrections.Select(x => x.ToDomain()).ToArray());
}

public sealed class ClassificationCorrectionDocument
{
    [BsonElement("id")] public required string Id { get; init; }
    [BsonElement("previousCategoryId")] public required string PreviousCategoryId { get; init; }
    [BsonElement("newCategoryId")] public required string NewCategoryId { get; init; }
    [BsonElement("previousIsTaxDeductible")] public bool PreviousIsTaxDeductible { get; init; }
    [BsonElement("newIsTaxDeductible")] public bool NewIsTaxDeductible { get; init; }
    [BsonElement("previousIsReimbursable")] public bool PreviousIsReimbursable { get; init; }
    [BsonElement("newIsReimbursable")] public bool NewIsReimbursable { get; init; }
    [BsonElement("previousAssignmentSource")] public required string PreviousAssignmentSource { get; init; }
    [BsonElement("newAssignmentSource")] public required string NewAssignmentSource { get; init; }
    [BsonElement("previousAppliedRuleId"), BsonIgnoreIfNull] public string? PreviousAppliedRuleId { get; init; }
    [BsonElement("newAppliedRuleId"), BsonIgnoreIfNull] public string? NewAppliedRuleId { get; init; }
    [BsonElement("reasonCode")] public required string ReasonCode { get; init; }
    [BsonElement("note"), BsonIgnoreIfNull] public string? Note { get; init; }
    [BsonElement("createdAt"), BsonDateTimeOptions(Kind = DateTimeKind.Utc)] public DateTime CreatedAt { get; init; }
    [BsonElement("previousVersion")] public long PreviousVersion { get; init; }
    [BsonElement("newVersion")] public long NewVersion { get; init; }
    [BsonElement("reversesCorrectionId"), BsonIgnoreIfNull] public string? ReversesCorrectionId { get; init; }

    public static ClassificationCorrectionDocument FromDomain(ClassificationCorrection value) => new()
    {
        Id = value.Id.ToString("D"),
        PreviousCategoryId = value.PreviousCategoryId.ToString("D"),
        NewCategoryId = value.NewCategoryId.ToString("D"),
        PreviousIsTaxDeductible = value.PreviousIsTaxDeductible,
        NewIsTaxDeductible = value.NewIsTaxDeductible,
        PreviousIsReimbursable = value.PreviousIsReimbursable,
        NewIsReimbursable = value.NewIsReimbursable,
        PreviousAssignmentSource = value.PreviousAssignmentSource,
        NewAssignmentSource = value.NewAssignmentSource,
        PreviousAppliedRuleId = value.PreviousAppliedRuleId?.ToString("D"),
        NewAppliedRuleId = value.NewAppliedRuleId?.ToString("D"),
        ReasonCode = value.ReasonCode,
        Note = value.Note,
        CreatedAt = value.CreatedAt.UtcDateTime,
        PreviousVersion = value.PreviousVersion,
        NewVersion = value.NewVersion,
        ReversesCorrectionId = value.ReversesCorrectionId?.ToString("D")
    };

    public ClassificationCorrection ToDomain() => new(Guid.Parse(Id), Guid.Parse(PreviousCategoryId), Guid.Parse(NewCategoryId),
        PreviousIsTaxDeductible, NewIsTaxDeductible, PreviousIsReimbursable, NewIsReimbursable,
        PreviousAssignmentSource, NewAssignmentSource,
        PreviousAppliedRuleId is null ? null : Guid.Parse(PreviousAppliedRuleId),
        NewAppliedRuleId is null ? null : Guid.Parse(NewAppliedRuleId), ReasonCode, Note,
        new DateTimeOffset(CreatedAt, TimeSpan.Zero), PreviousVersion, NewVersion,
        ReversesCorrectionId is null ? null : Guid.Parse(ReversesCorrectionId));
}
