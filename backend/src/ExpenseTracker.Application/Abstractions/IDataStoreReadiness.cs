namespace ExpenseTracker.Application.Abstractions;

public interface IDataStoreReadiness
{
    Task<bool> CheckAsync(CancellationToken cancellationToken);
}

