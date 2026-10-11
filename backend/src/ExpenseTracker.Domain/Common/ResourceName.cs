using System.Text;

namespace ExpenseTracker.Domain.Common;

public static class ResourceName
{
    public static string Validate(string name)
    {
        var value = name?.Trim();
        if (string.IsNullOrEmpty(value) || value.Length > 100)
            throw new DomainValidationException("name", "Name must contain between 1 and 100 characters.");
        return value;
    }

    public static string Normalize(string name) => Validate(name).Normalize(NormalizationForm.FormC).ToUpperInvariant();

    public static void RequireVersion(long expectedVersion, long currentVersion)
    {
        if (expectedVersion < 1)
            throw new DomainValidationException("version", "A positive version is required.");
        if (expectedVersion != currentVersion)
            throw new LedgerConflictException("The resource changed. Reload and retry with its current version.");
    }
}
