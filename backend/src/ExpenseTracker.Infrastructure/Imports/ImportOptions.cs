namespace ExpenseTracker.Infrastructure.Imports;

// Deliberately not bound to configuration or exposed over HTTP. Tests may lower operational timing.
public sealed class ImportOptions
{
    public int WorkerCount { get; set; } = 2;
    public bool CleanupEnabled { get; set; } = true;
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(1);
    public TimeSpan RenewalInterval { get; set; } = TimeSpan.FromSeconds(20);
    public TimeSpan CleanupInterval { get; set; } = TimeSpan.FromMinutes(1);
}
