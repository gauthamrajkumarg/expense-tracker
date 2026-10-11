using System.Globalization;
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
                Format(income), Format(expense), Format(checked(account.OpeningBalance.Value + income - expense)));
        }).ToArray());
    }, cancellationToken);

    private static string Format(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);
}
