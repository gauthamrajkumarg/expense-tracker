using ExpenseTracker.Application.Identity;

namespace ExpenseTracker.Application.Transactions;

public sealed record InterpretTransactionRequest(string Text);
public sealed record DraftField<T>(T? Value, string Source, string Confidence, string? Warning = null);
public sealed record TransactionDraft(DraftField<string> Amount, DraftField<string> Currency,
    DraftField<string> TransactionType, DraftField<string> OccurredOn, DraftField<string> AccountId,
    DraftField<string> CategoryId, DraftField<string> Merchant, bool RequiresReview, bool Unsupported,
    IReadOnlyList<string> Warnings);

public interface ITransactionDraftInterpreter
{
    Task<TransactionDraft> InterpretAsync(UserIdentity owner, InterpretTransactionRequest request, CancellationToken cancellationToken);
}
