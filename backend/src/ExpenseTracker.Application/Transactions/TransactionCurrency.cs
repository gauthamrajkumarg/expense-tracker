using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Money;

namespace ExpenseTracker.Application.Transactions;

internal static class TransactionCurrency
{
    internal static CurrencyCode Parse(string value)
    {
        try { return CurrencyCode.Create(value); }
        catch (DomainValidationException) { throw new DomainValidationException("currency", "Choose a supported ISO 4217 currency code."); }
    }
}
