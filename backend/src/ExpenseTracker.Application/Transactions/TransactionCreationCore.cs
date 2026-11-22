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

// Joins the caller's write transaction. The outermost caller owns reconciliation and normalization.
public sealed class TransactionCreationCore(ITransactionRepository repository, IFinancialAccountRepository accounts,
    ICategoryRepository categories, TimeProvider timeProvider)
{
    public static string Fingerprint(CreateTransactionCommand command)
    {
        if (command.OperationId == Guid.Empty)
            throw new DomainValidationException("operationId", "A nonempty operation UUID is required.");
        // Fixed field order and typed UUID/date values make the request fingerprint independent
        // of JSON layout. Preserve text verbatim so changed content always conflicts, even if invalid.
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            command.AccountId,
            command.CategoryId,
            command.TransactionType,
            command.Amount,
            command.OccurredOn,
            command.Note,
            command.Currency,
            command.Merchant,
            command.AssignmentSource
        })));
    }
    public async Task<FinancialTransaction> CreateAsync(UserIdentity owner, CreateTransactionCommand command, CancellationToken ct)
    {
        var fingerprint = Fingerprint(command);
        var existing = await repository.FindCreateReceiptAsync(owner, command.OperationId, ct);
        if (existing is not null) return Replay(existing, fingerprint);
        var (account, category) = await References(owner, command.AccountId, command.CategoryId, command.Currency, ct);
        var transaction = FinancialTransaction.Create(OwnerKey.Create(owner.Issuer, owner.Subject), account, category,
            command.TransactionType, MoneyAmount.Create(DecimalAmount.Parse(command.Amount, "amount")), command.OccurredOn, command.Note,
            DateTimeOffset.FromUnixTimeMilliseconds(timeProvider.GetUtcNow().ToUnixTimeMilliseconds()), command.Merchant,
            command.AssignmentSource);
        await repository.CreateAsync(owner, transaction, ct);
        await repository.SaveCreateReceiptAsync(owner, command.OperationId, new(fingerprint, transaction), ct);
        return transaction;
    }
    public static FinancialTransaction Replay(TransactionCreateReceipt receipt, string fingerprint) =>
        receipt.Fingerprint == fingerprint ? receipt.Transaction :
            throw new LedgerConflictException("The operation UUID was already used with a different transaction request.");

    private async Task<(FinancialAccount, Category)> References(UserIdentity owner, Guid accountId, Guid categoryId, string? currency, CancellationToken ct)
    {
        var account = await accounts.FindAsync(owner, accountId, ct) ?? throw new LedgerNotFoundException();
        var category = await categories.FindAsync(owner, categoryId, ct) ?? throw new LedgerNotFoundException();
        if (currency is not null && TransactionCurrency.Parse(currency) != account.Currency)
            throw new DomainValidationException("currency", "Currency must match the selected account.");
        return (account, category);
    }

}
