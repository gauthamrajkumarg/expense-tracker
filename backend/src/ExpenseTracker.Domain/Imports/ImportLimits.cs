namespace ExpenseTracker.Domain.Imports;

public static class ImportLimits
{
    public const int MaxDecodedBytes = 2 * 1024 * 1024;
    public const int MaxDataRows = 5000;
    public const int MaxColumns = 32;
    public const int MaxHeaderCharacters = 200;
    public const int MaxCellCharacters = 4096;
    public const int MaxRequestBytes = 3 * 1024 * 1024;
    public const int DefaultPageSize = 50;
    public const int MaxPageSize = 100;
    public const int MaxCorrectionRows = 50;
    public const int MaxCorrectionRequestBytes = 256 * 1024;
    public const int MaxPersistedPayloadBytes = 8 * 1024 * 1024;
    public static readonly TimeSpan DraftLifetime = TimeSpan.FromHours(24);
    public static readonly TimeSpan RetryLifetime = TimeSpan.FromDays(7);
}
