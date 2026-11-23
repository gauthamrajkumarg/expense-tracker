using ExpenseTracker.Application.Accounts;
using ExpenseTracker.Application.Categories;
using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Ledger;
using ExpenseTracker.Domain.Accounts;
using ExpenseTracker.Domain.Categories;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Money;
using ExpenseTracker.Domain.Transactions;

namespace ExpenseTracker.Application.Transactions;

public sealed record CreateTransactionCommand(Guid OperationId, Guid AccountId, Guid CategoryId, string TransactionType, string Amount,
    DateOnly OccurredOn, string? Note = null, string? Currency = null, string? Merchant = null,
    string AssignmentSource = TransactionAssignmentSource.Manual);
public sealed record UpdateTransactionCommand(Guid AccountId, Guid CategoryId, string TransactionType, string Amount,
    DateOnly OccurredOn, long Version, string? Note = null, string? Currency = null, string? Merchant = null);

public sealed class TransactionService(ITransactionRepository repository, IFinancialAccountRepository accounts,
    ICategoryRepository categories, ILedgerWriteCoordinator writes, TimeProvider timeProvider, ITransactionNormalizationAccess normalization)
{
    private readonly TransactionCreationCore creation = new(repository, accounts, categories, timeProvider);

    public async Task<FinancialTransaction> GetAsync(UserIdentity owner, Guid id, CancellationToken cancellationToken) =>
        await repository.FindAsync(owner, id, cancellationToken) ?? throw new LedgerNotFoundException();

    public async Task<FinancialTransaction> CreateAsync(UserIdentity owner, CreateTransactionCommand command, CancellationToken cancellationToken)
    {
        var fingerprint = TransactionCreationCore.Fingerprint(command);
        FinancialTransaction transaction;
        try
        {
            transaction = await writes.ExecuteAsync(async ct =>
            {
                return await creation.CreateAsync(owner, command, ct);
            }, cancellationToken);
        }
        catch
        {
            // The coordinator has disposed its transaction/session here. Duplicate-key aborts and
            // unknown commit outcomes must be reconciled with an independent committed read.
            // If there is no receipt, propagate the failure: never attempt a second unkeyed write.
            var existing = await repository.FindCreateReceiptAsync(owner, command.OperationId, cancellationToken);
            if (existing is null) throw;
            transaction = TransactionCreationCore.Replay(existing, fingerprint);
        }
        await NormalizeBestEffort(owner, transaction.Id, transaction.Version, command.OperationId, cancellationToken);
        return transaction;
    }

    public async Task<FinancialTransaction> UpdateAsync(UserIdentity owner, Guid id, UpdateTransactionCommand command, CancellationToken cancellationToken)
    {
        var updated = await writes.ExecuteAsync(async ct =>
        {
            var current = await GetAsync(owner, id, ct);
            ResourceName.RequireVersion(command.Version, current.Version);
            var (account, category) = await References(owner, command.AccountId, command.CategoryId, command.Currency, ct);
            var updated = current.Update(account, category, command.TransactionType, MoneyAmount.Create(DecimalAmount.Parse(command.Amount, "amount")),
                command.OccurredOn, command.Note, command.Version, timeProvider.GetUtcNow(), command.Merchant);
            if (!await repository.TryUpdateAsync(owner, updated, command.Version,
                account.IsArchived && account.Id == current.AccountId,
                category.IsArchived && category.Id == current.CategoryId, ct)) throw Changed();
            return updated;
        }, cancellationToken);
        await NormalizeBestEffort(owner, updated.Id, updated.Version, Guid.NewGuid(), cancellationToken);
        return updated;
    }

    internal async Task NormalizeBestEffort(UserIdentity owner, Guid id, long version, Guid operationId, CancellationToken cancellationToken)
    {
        try { await normalization.NormalizeVersionAsync(owner, id, version, operationId, cancellationToken); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            NormalizationBoundaryTelemetry.Record("write", "canceled");
        }
        catch (Exception)
        {
            // The original is already committed. Report only a bounded classification.
            NormalizationBoundaryTelemetry.Record("write", "failed");
        }
    }

    public Task<FinancialTransaction> DeleteAsync(UserIdentity owner, Guid id, long version, CancellationToken cancellationToken) =>
        writes.ExecuteAsync(async ct =>
        {
            var current = await GetAsync(owner, id, ct);
            var deleted = current.Delete(version, timeProvider.GetUtcNow());
            if (!await repository.TryUpdateAsync(owner, deleted, version, false, false, ct)) throw Changed();
            return deleted;
        }, cancellationToken);

    private async Task<(FinancialAccount, Category)> References(UserIdentity owner, Guid accountId, Guid categoryId, string? currency, CancellationToken ct)
    {
        var account = await accounts.FindAsync(owner, accountId, ct) ?? throw new LedgerNotFoundException();
        var category = await categories.FindAsync(owner, categoryId, ct) ?? throw new LedgerNotFoundException();
        if (currency is not null && TransactionCurrency.Parse(currency) != account.Currency)
            throw new DomainValidationException("currency", "Currency must match the selected account.");
        return (account, category);
    }

    private static LedgerConflictException Changed() => new("The transaction changed. Reload and retry with its current version.");
}
