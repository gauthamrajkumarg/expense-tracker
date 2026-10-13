using System.Globalization;
using System.Numerics;
using ExpenseTracker.Application.Accounts;
using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Ledger;

namespace ExpenseTracker.Application.Transactions;

public sealed record AccountTransactionTotals(Guid AccountId, string Currency, decimal Income, decimal Expense);
public sealed record AccountLedgerSummary(Guid AccountId, string Name, string Status, string Currency, string Income, string Expense, string Available);
public sealed record LedgerSummary(IReadOnlyList<AccountLedgerSummary> Accounts);

public sealed class LedgerSummaryQueries(ITransactionRepository transactions, IFinancialAccountRepository accounts, ILedgerWriteCoordinator snapshot)
{
    public Task<LedgerSummary> GetAsync(UserIdentity owner, CancellationToken cancellationToken) => snapshot.ExecuteAsync(async ct =>
    {
        var owned = await accounts.ListAsync(owner, true, ct);
        var totals = await transactions.TotalsAsync(owner, ct);
        return new LedgerSummary(owned.Select(account =>
        {
            var total = totals.SingleOrDefault(t => t.AccountId == account.Id && t.Currency == account.Currency.Value);
            var income = total?.Income ?? 0; var expense = total?.Expense ?? 0;
            return new AccountLedgerSummary(account.Id, account.Name, account.IsArchived ? "archived" : "active", account.Currency.Value,
                Format(income), Format(expense), FormatExact(account.OpeningBalance.Value, income, -expense));
        }).ToArray());
    }, cancellationToken);

    private static string Format(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);

    private static string FormatExact(params decimal[] values)
    {
        var parts = values.Select(value =>
        {
            var bits = decimal.GetBits(value);
            var scale = (bits[3] >> 16) & 0xff;
            var significand = ((BigInteger)(uint)bits[2] << 64) | ((BigInteger)(uint)bits[1] << 32) | (uint)bits[0];
            return (Significand: (bits[3] & int.MinValue) == 0 ? significand : -significand, Scale: scale);
        }).ToArray();
        var scale = parts.Max(part => part.Scale);
        var total = parts.Aggregate(BigInteger.Zero,
            (sum, part) => sum + part.Significand * BigInteger.Pow(10, scale - part.Scale));
        while (scale > 0 && BigInteger.Remainder(total, 10) == 0)
        {
            total /= 10;
            scale--;
        }
        var negative = total.Sign < 0;
        var digits = BigInteger.Abs(total).ToString(CultureInfo.InvariantCulture);
        if (scale == 0) return (negative ? "-" : "") + digits;
        digits = digits.PadLeft(scale + 1, '0');
        return (negative ? "-" : "") + digits[..^scale] + "." + digits[^scale..];
    }
}
