using ExpenseTracker.Domain.Imports;
namespace ExpenseTracker.Api.Endpoints;
// Private operational settings are never configuration-bound or exposed as transport DTOs.
public sealed class ImportBoundaryLimits
{
    public int UploadBytes { get; set; } = ImportLimits.MaxRequestBytes;
    public int CorrectionBytes { get; set; } = ImportLimits.MaxCorrectionRequestBytes;
    public int ParsingConcurrency { get; set; } = 4;
    public int CallsPerMinute { get; set; } = 5;
}
