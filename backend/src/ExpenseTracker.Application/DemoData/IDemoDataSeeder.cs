using ExpenseTracker.Application.Identity;

namespace ExpenseTracker.Application.DemoData;

public interface IDemoDataSeeder
{
    Task EnsureSeededAsync(UserIdentity owner, CancellationToken cancellationToken);
}

public sealed class DisabledDemoDataSeeder : IDemoDataSeeder
{
    public Task EnsureSeededAsync(UserIdentity owner, CancellationToken cancellationToken) => Task.CompletedTask;
}
