using ExpenseTracker.Application.Identity;

namespace ExpenseTracker.Application.Insights;

public interface IInsightRepository
{
    Task<InsightSourceData> ReadAsync(UserIdentity owner, DateOnly through, CancellationToken cancellationToken);
}
