using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Insights;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Planning;

namespace ExpenseTracker.Application.Planning;

public sealed class MonthlyBudgetService(IMonthlyBudgetRepository repository, TimeProvider clock)
{
    public Task<MonthlyBudget?> GetAsync(UserIdentity owner, string month, CancellationToken ct)
    {
        _ = YearMonth.Parse(month);
        return repository.FindAsync(owner, month, ct);
    }

    public async Task<MonthlyBudget> PutAsync(UserIdentity owner, string month, string amount, long? version, CancellationToken ct)
    {
        _ = YearMonth.Parse(month);
        var current = await repository.FindAsync(owner, month, ct);
        if (current is null)
        {
            if (version is not null and not 0) throw new LedgerConflictException("The budget does not exist at that version.");
            var created = MonthlyBudget.Create(Guid.NewGuid(), month, amount, clock.GetUtcNow());
            await repository.CreateAsync(owner, created, ct);
            return created;
        }
        if (version is null) throw new LedgerConflictException("A current version is required.");
        var updated = current.Update(amount, version.Value, clock.GetUtcNow());
        if (!await repository.TryUpdateAsync(owner, updated, version.Value, ct)) throw new LedgerConflictException("The budget changed.");
        return updated;
    }
}
