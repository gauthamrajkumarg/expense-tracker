using System.Security.Cryptography;
using System.Text;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Money;
using ExpenseTracker.Domain.Recurring;
using ExpenseTracker.Domain.Transactions;

namespace ExpenseTracker.Application.Recurring;

public static class RecurringFingerprint
{
    public static string Create(string normalizedMerchant, string currency, string cadence)
    {
        if (string.IsNullOrWhiteSpace(normalizedMerchant) || TransactionText.Normalize(normalizedMerchant) != normalizedMerchant)
            throw new DomainValidationException("merchant", "A normalized merchant is required.");
        var code = CurrencyCode.Create(currency).Value;
        var cadenceValue = RecurringCadence.Create(cadence).Value;
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"v1\n{normalizedMerchant}\n{code}\n{cadenceValue}"));
        return "v1_" + Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
