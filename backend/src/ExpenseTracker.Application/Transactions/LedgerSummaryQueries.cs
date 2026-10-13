using ExpenseTracker.Application.Accounts;
using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Ledger;

namespace ExpenseTracker.Application.Transactions;

public sealed record AccountTransactionTotals(Guid AccountId, string Currency, string Income, string Expense);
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
            var income = total?.Income ?? "0"; var expense = total?.Expense ?? "0";
            var available = ExactDecimal.FromDecimal(account.OpeningBalance.Value) + ExactDecimal.Parse(income) - ExactDecimal.Parse(expense);
            return new AccountLedgerSummary(account.Id, account.Name, account.IsArchived ? "archived" : "active", account.Currency.Value,
                income, expense, available.ToString());
        }).ToArray());
    }, cancellationToken);
}
