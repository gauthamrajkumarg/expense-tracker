using ExpenseTracker.Domain.Common;

namespace ExpenseTracker.Domain.Categories;

public sealed record Category
{
    private Category(Guid id, OwnerKey? ownerKey, string name, string type, string? icon, string? colorToken,
        bool isArchived, DateTimeOffset createdAt, DateTimeOffset updatedAt, long version)
    {
        if (id == Guid.Empty || version < 1) throw new DomainValidationException("category", "The category is invalid.");
        ValidateType(type);
        Id = id;
        OwnerKey = ownerKey;
        Name = ResourceName.Validate(name);
        Type = type;
        Icon = ValidateToken(icon, "icon");
        ColorToken = ValidateToken(colorToken, "colorToken");
        IsArchived = isArchived;
        CreatedAt = createdAt;
        UpdatedAt = updatedAt;
        Version = version;
    }

    public Guid Id { get; }
    public OwnerKey? OwnerKey { get; }
    public bool IsSystem => OwnerKey is null;
    public string Name { get; }
    public string NormalizedName => ResourceName.Normalize(Name);
    public string Type { get; }
    public string? Icon { get; }
    public string? ColorToken { get; }
    public bool IsArchived { get; }
    public string Status => IsArchived ? "archived" : "active";
    public DateTimeOffset CreatedAt { get; }
    public DateTimeOffset UpdatedAt { get; }
    public long Version { get; }

    public static Category Create(OwnerKey ownerKey, string name, string type, DateTimeOffset now,
        string? icon = null, string? colorToken = null)
    {
        ArgumentNullException.ThrowIfNull(ownerKey);
        return new(Guid.NewGuid(), ownerKey, name, type, icon, colorToken, false, now, now, 1);
    }

    public static Category CreateSystem(Guid id, string name, string type, DateTimeOffset now,
        string? icon = "tag", string? colorToken = "slate") =>
        new(id, null, name, type, icon, colorToken, false, now, now, 1);

    public Category Update(string name, string type, long expectedVersion, DateTimeOffset now,
        bool isReferenced = false, string? icon = null, string? colorToken = null)
    {
        RequireMutable(expectedVersion);
        ValidateType(type);
        if (isReferenced && type != Type) throw new LedgerConflictException("A referenced category cannot change type.");
        return new(Id, OwnerKey, name, type, icon ?? Icon, colorToken ?? ColorToken, false, CreatedAt, now, checked(Version + 1));
    }

    public Category Archive(long expectedVersion, DateTimeOffset now)
    {
        RequireMutable(expectedVersion);
        return new(Id, OwnerKey, Name, Type, Icon, ColorToken, true, CreatedAt, now, checked(Version + 1));
    }

    private void RequireMutable(long expectedVersion)
    {
        ResourceName.RequireVersion(expectedVersion, Version);
        if (IsSystem) throw new LedgerConflictException("System categories cannot be changed.");
        if (IsArchived) throw new LedgerConflictException("The category is archived.");
    }

    public static void ValidateType(string type)
    {
        if (type is not ("income" or "expense")) throw new DomainValidationException("type", "Category type must be income or expense.");
    }

    public static string? ValidateToken(string? token, string field)
    {
        if (token is null) return null;
        var value = token.Trim();
        if (value.Length is < 1 or > 64)
            throw new DomainValidationException(field, "Presentation tokens must contain between 1 and 64 characters.");
        return value;
    }

    public static Category Rehydrate(Guid id, OwnerKey? ownerKey, string name, string type, string? icon, string? colorToken,
        bool isArchived, DateTimeOffset createdAt, DateTimeOffset updatedAt, long version) =>
        new(id, ownerKey, name, type, icon, colorToken, isArchived, createdAt, updatedAt, version);
}
