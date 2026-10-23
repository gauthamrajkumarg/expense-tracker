using System.Security.Cryptography;
using System.Text.Json;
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
    DateOnly OccurredOn, string? Note = null, string? Currency = null, string? Merchant = null);
public sealed record UpdateTransactionCommand(Guid AccountId, Guid CategoryId, string TransactionType, string Amount,
    DateOnly OccurredOn, long Version, string? Note = null, string? Currency = null, string? Merchant = null);

public sealed class TransactionService(ITransactionRepository repository, IFinancialAccountRepository accounts,
    ICategoryRepository categories, ILedgerWriteCoordinator writes, TimeProvider timeProvider, ITransactionNormalizationAccess normalization)
{
    public async Task<FinancialTransaction> GetAsync(UserIdentity owner, Guid id, CancellationToken cancellationToken) =>
        await repository.FindAsync(owner, id, cancellationToken) ?? throw new LedgerNotFoundException();

    public async Task<FinancialTransaction> CreateAsync(UserIdentity owner, CreateTransactionCommand command, CancellationToken cancellationToken)
    {
        if (command.OperationId == Guid.Empty)
            throw new DomainValidationException("operationId", "A nonempty operation UUID is required.");
        // Fixed field order and typed UUID/date values make the request fingerprint independent
        // of JSON layout. Preserve text verbatim so changed content always conflicts, even if invalid.
        var fingerprint = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            command.AccountId,
            command.CategoryId,
            command.TransactionType,
            command.Amount,
            command.OccurredOn,
            command.Note,
            command.Currency,
            command.Merchant
        })));
        FinancialTransaction transaction;
        try
        {
            transaction = await writes.ExecuteAsync(async ct =>
            {
                var existing = await repository.FindCreateReceiptAsync(owner, command.OperationId, ct);
                if (existing is not null) return Replay(existing, fingerprint);
                var (account, category) = await References(owner, command.AccountId, command.CategoryId, command.Currency, ct);
                var transaction = FinancialTransaction.Create(OwnerKey.Create(owner.Issuer, owner.Subject), account, category,
                    command.TransactionType, MoneyAmount.Create(DecimalAmount.Parse(command.Amount, "amount")), command.OccurredOn, command.Note,
                    DateTimeOffset.FromUnixTimeMilliseconds(timeProvider.GetUtcNow().ToUnixTimeMilliseconds()), command.Merchant);
                await repository.CreateAsync(owner, transaction, ct);
                await repository.SaveCreateReceiptAsync(owner, command.OperationId, new(fingerprint, transaction), ct);
                return transaction;
            }, cancellationToken);
        }
        catch
        {
            // The coordinator has disposed its transaction/session here. Duplicate-key aborts and
            // unknown commit outcomes must be reconciled with an independent committed read.
            // If there is no receipt, propagate the failure: never attempt a second unkeyed write.
            var existing = await repository.FindCreateReceiptAsync(owner, command.OperationId, cancellationToken);
            if (existing is null) throw;
            transaction = Replay(existing, fingerprint);
        }
        await NormalizeBestEffort(owner, transaction.Id, transaction.Version, command.OperationId, cancellationToken);
        return transaction;
    }

    private static FinancialTransaction Replay(TransactionCreateReceipt receipt, string fingerprint) =>
        receipt.Fingerprint == fingerprint ? receipt.Transaction :
            throw new LedgerConflictException("The operation UUID was already used with a different transaction request.");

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

    private async Task NormalizeBestEffort(UserIdentity owner, Guid id, long version, Guid operationId, CancellationToken cancellationToken)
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
