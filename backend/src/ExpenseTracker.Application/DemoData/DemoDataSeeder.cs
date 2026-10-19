using ExpenseTracker.Application.Accounts;
using ExpenseTracker.Application.Categories;
using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Ledger;
using ExpenseTracker.Application.Profiles;
using ExpenseTracker.Application.Transactions;

namespace ExpenseTracker.Application.DemoData;

public sealed class DemoDataSeeder(IUserProfileRepository profiles, IDemoSeedRepository seeds,
    FinancialAccountService accounts, CategoryService categories, TransactionService transactions,
    ILedgerWriteCoordinator writes) : IDemoDataSeeder
{
    public const string DataSetVersion = "synthetic-cross-border-v1";

    public async Task EnsureSeededAsync(UserIdentity owner, CancellationToken cancellationToken)
    {
        var profile = await profiles.FindAsync(owner, cancellationToken);
        if (profile?.HomeCurrency is null || string.IsNullOrWhiteSpace(profile.DisplayName)) return;
        var state = await seeds.FindAsync(owner, DataSetVersion, cancellationToken);
        if (state is null)
        {
            try
            {
                state = await writes.ExecuteAsync(async ct =>
                {
                    // The driver may retry this callback after a concurrent claim commits.
                    var found = await seeds.FindAsync(owner, DataSetVersion, ct);
                    if (found is not null) return found;
                    var candidate = await seeds.HasOwnedLedgerAsync(owner, ct)
                        ? new DemoSeedState(DataSetVersion, "skipped", [], [], [])
                        : await CreateReferences(owner, profile.HomeCurrency.Value, ct);
                    await seeds.InsertAsync(owner, candidate, ct);
                    return candidate;
                }, cancellationToken);
            }
            catch
            {
                // Reconcile only after the coordinator has disposed the aborted/uncertain session.
                state = await seeds.FindAsync(owner, DataSetVersion, cancellationToken);
                if (state is null) throw;
            }
        }
        if (state.Status != "pending") return;
        foreach (var command in state.Transactions)
        {
            var current = await seeds.FindAsync(owner, DataSetVersion, cancellationToken);
            if (current?.Status != "pending") return;
            // One read snapshot prevents a competing seed commit between receipt and ledger reads
            // from being mistaken for a real user transaction.
            if (!await writes.ExecuteAsync(ct => seeds.CanResumeAsync(owner, state, ct), cancellationToken))
            {
                await seeds.FinishAsync(owner, DataSetVersion, "abandoned", cancellationToken);
                return;
            }
            // Outside the initial reference transaction: original writes commit before normalization.
            // The immutable receipt makes replay safe even after edits/deletes or a lost response.
            await transactions.CreateAsync(owner, command, cancellationToken);
        }
        await seeds.FinishAsync(owner, DataSetVersion, "complete", cancellationToken);
    }

    private async Task<DemoSeedState> CreateReferences(UserIdentity owner, string homeCurrency, CancellationToken ct)
    {
        var currencies = new[] { homeCurrency, "USD", "EUR", "GBP", "JPY" };
        var ids = new Guid[currencies.Length];
        for (var i = 0; i < currencies.Length; i++)
        {
            var name = i == 0 ? "DEMO - Synthetic home wallet" : $"DEMO - Synthetic {currencies[i]} wallet";
            ids[i] = (await accounts.CreateAsync(owner, new(name, "cash", currencies[i], "0"), ct)).Id;
        }
        var category = await categories.CreateAsync(owner, new("DEMO - Synthetic purchases", "expense"), ct);
        var date = new DateOnly(2026, 10, 16);
        CreateTransactionCommand Row(int account, string amount, DateOnly day, string label) =>
            new(Guid.NewGuid(), ids[account], category.Id, "expense", amount, day,
                "Synthetic demo data; no real purchase.", currencies[account], "DEMO - " + label);
        return new(DataSetVersion, "pending", ids, [category.Id],
        [
            Row(0, "12.50", date, "Home currency example"),
            Row(1, "10", date, "Historical USD example"),
            Row(2, "4", date, "Historical EUR example"),
            Row(3, "3.25", date, "Stale GBP fixture"),
            Row(4, "100", date, "Unavailable JPY fixture"),
            Row(1, "8", new DateOnly(2026, 10, 17), "Unavailable weekend fixture")
        ]);
    }
}
