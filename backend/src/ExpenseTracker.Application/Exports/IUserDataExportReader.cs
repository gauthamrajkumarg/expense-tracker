using ExpenseTracker.Application.Identity;

namespace ExpenseTracker.Application.Exports;

public sealed record UserDataExport(string? HomeCurrency,
    IReadOnlyDictionary<string, IReadOnlyList<IReadOnlyDictionary<string, string?>>> Files);
public interface IUserDataExportReader
{
    Task<UserDataExport> ReadAsync(UserIdentity owner, CancellationToken cancellationToken);
}
