namespace ExpenseTracker.Infrastructure.Identity;

public sealed class RedisSessionOptions
{
    public string ConnectionString { get; set; } = string.Empty;
}
