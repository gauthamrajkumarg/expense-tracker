using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Ledger;
using ExpenseTracker.Domain.Accounts;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Money;

namespace ExpenseTracker.Application.Accounts;

public sealed record CreateFinancialAccountCommand(string Name, string Type, string Currency, string OpeningBalance);
public sealed record UpdateFinancialAccountCommand(string Name, long Version);

public sealed class FinancialAccountService(IFinancialAccountRepository repository, TimeProvider timeProvider)
{
    public Task<IReadOnlyList<FinancialAccount>> ListAsync(UserIdentity owner, bool includeArchived, CancellationToken cancellationToken) =>
        repository.ListAsync(owner, includeArchived, cancellationToken);

    public async Task<FinancialAccount> GetAsync(UserIdentity owner, Guid id, CancellationToken cancellationToken) =>
        await repository.FindAsync(owner, id, cancellationToken) ?? throw new LedgerNotFoundException();

    public async Task<FinancialAccount> CreateAsync(UserIdentity owner, CreateFinancialAccountCommand command, CancellationToken cancellationToken)
    {
        var openingBalance = DecimalAmount.Parse(command.OpeningBalance, "openingBalance");
        var account = FinancialAccount.Create(OwnerKey.Create(owner.Issuer, owner.Subject), command.Name,
            command.Type, CurrencyCode.Create(command.Currency), MoneyAmount.Create(openingBalance), timeProvider.GetUtcNow());
        await repository.CreateAsync(owner, account, cancellationToken);
        return account;
    }

    public async Task<FinancialAccount> UpdateAsync(UserIdentity owner, Guid id, UpdateFinancialAccountCommand command, CancellationToken cancellationToken)
    {
        var current = await GetAsync(owner, id, cancellationToken);
        var updated = current.Update(command.Name, command.Version, timeProvider.GetUtcNow());
        if (!await repository.TryUpdateAsync(owner, updated, command.Version, cancellationToken))
            throw new LedgerConflictException("The account changed. Reload and retry with its current version.");
        return updated;
    }

    public async Task<FinancialAccount> ArchiveAsync(UserIdentity owner, Guid id, long version, CancellationToken cancellationToken)
    {
        var current = await GetAsync(owner, id, cancellationToken);
        var updated = current.Archive(version, timeProvider.GetUtcNow());
        if (!await repository.TryUpdateAsync(owner, updated, version, cancellationToken))
            throw new LedgerConflictException("The account changed. Reload and retry with its current version.");
        return updated;
    }
}
