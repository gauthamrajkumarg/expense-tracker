using System.Text.Json.Serialization;
using ExpenseTracker.Domain.Categories;

namespace ExpenseTracker.Api.Contracts;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateCategoryRequest(string Name, string TransactionType, string? Icon = null, string? ColorToken = null);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateCategoryRequest(string Name, string TransactionType, long Version, string? Icon = null, string? ColorToken = null);

public sealed record CategoryResponse(Guid Id, string Name, string TransactionType, string? Icon, string? ColorToken,
    bool IsSystemDefault, string Status, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, long Version)
{
    public static CategoryResponse FromDomain(Category category) =>
        new(category.Id, category.Name, category.Type, category.Icon, category.ColorToken, category.IsSystem,
            category.Status, category.CreatedAt, category.UpdatedAt, category.Version);
}
