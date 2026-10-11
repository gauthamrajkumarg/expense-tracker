using ExpenseTracker.Domain.Categories;

namespace ExpenseTracker.Application.Categories;

public static class SystemCategories
{
    private static readonly DateTimeOffset SeededAt = DateTimeOffset.Parse("2026-10-06T00:00:00Z");
    public static IReadOnlyList<Category> All { get; } = Array.AsReadOnly(new[]
    {
        Category.CreateSystem(Guid.Parse("00000000-0000-0000-0000-000000000001"), "Salary", "income", SeededAt, "briefcase", "green"),
        Category.CreateSystem(Guid.Parse("00000000-0000-0000-0000-000000000002"), "Food", "expense", SeededAt, "utensils", "orange"),
        Category.CreateSystem(Guid.Parse("00000000-0000-0000-0000-000000000003"), "Other income", "income", SeededAt, "plus", "green"),
        Category.CreateSystem(Guid.Parse("00000000-0000-0000-0000-000000000004"), "Other expense", "expense", SeededAt, "tag", "slate")
    });
}
