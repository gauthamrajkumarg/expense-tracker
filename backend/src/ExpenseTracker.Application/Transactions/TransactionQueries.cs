using ExpenseTracker.Application.Identity;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Transactions;

namespace ExpenseTracker.Application.Transactions;

public sealed record TransactionFilter(Guid? AccountId = null, Guid? CategoryId = null, string? TransactionType = null,
    string? Currency = null, DateOnly? From = null, DateOnly? To = null, string? Query = null, string? NormalizedMerchant = null);
public sealed record TransactionPage(IReadOnlyList<FinancialTransaction> Items, string? NextCursor);

public sealed class TransactionQueries(ITransactionRepository repository, ITransactionNormalizationAccess normalization)
{
    public async Task<TransactionNormalizationView?> GetNormalizationAsync(UserIdentity owner, FinancialTransaction transaction,
        CancellationToken cancellationToken)
    {
        try
        {
            var view = await normalization.GetCurrentAsync(owner, transaction.Id, cancellationToken);
            return view?.Snapshot.TransactionVersion == transaction.Version ? view : null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception)
        {
            NormalizationBoundaryTelemetry.Record("read", "failed");
            return null;
        }
    }
    public async Task<TransactionPage> ListAsync(UserIdentity owner, TransactionFilter filter, TransactionCursor? cursor,
        int limit, CancellationToken cancellationToken)
    {
        if (limit is < 1 or > 100) throw new DomainValidationException("limit", "Limit must be between 1 and 100.");
        if (filter.TransactionType is not null) FinancialTransaction.ValidateType(filter.TransactionType);
        if (filter.From > filter.To) throw new DomainValidationException("from", "The date range is invalid.");
        if (filter.Currency is not null) filter = filter with { Currency = TransactionCurrency.Parse(filter.Currency).Value };
        if (filter.Query?.Length > 100 || filter.Query?.Any(char.IsControl) == true)
            throw new DomainValidationException("query", "Search must contain at most 100 characters without control characters.");
        filter = filter with { Query = TransactionText.Normalize(filter.Query) };
        var items = await repository.ListAsync(owner, filter, cursor, limit + 1, cancellationToken);
        var page = items.Take(limit).ToArray();
        return new(page, items.Count > limit ? new TransactionCursor(page[^1].OccurredOn, page[^1].Id).Encode() : null);
    }
}
