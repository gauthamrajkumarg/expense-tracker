using System.Text;

namespace ExpenseTracker.Domain.Transactions;

public static class TransactionText
{
    public static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null
        : string.Join(' ', value.Normalize(NormalizationForm.FormKC).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();
}
