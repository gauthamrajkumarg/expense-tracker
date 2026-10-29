using System.IO.Compression;
using ExpenseTracker.Application.Exports;
using ExpenseTracker.Application.Identity;
using Xunit;

namespace ExpenseTracker.UnitTests.Exports;

public sealed class UserDataExportServiceTests
{
    [Fact]
    public async Task Creates_deterministic_safe_csv_and_manifest_without_formula_cells()
    {
        var reader = new FakeReader();
        var bytes = await new UserDataExportService(reader, TimeProvider.System).CreateAsync(new UserIdentity("issuer", "owner"), default);
        using var zip = new ZipArchive(new MemoryStream(bytes));
        Assert.Equal(["accounts.csv", "manifest.json"], zip.Entries.Select(x => x.FullName).Order().ToArray());
        using var text = new StreamReader(zip.GetEntry("accounts.csv")!.Open());
        var csv = await text.ReadToEndAsync();
        Assert.Contains("'=SUM(1,1)", csv);
        Assert.Contains("\"Everyday, main\"", csv);
    }

    private sealed class FakeReader : IUserDataExportReader
    {
        public Task<UserDataExport> ReadAsync(UserIdentity owner, CancellationToken ct) => Task.FromResult(new UserDataExport("THB",
            new Dictionary<string, IReadOnlyList<IReadOnlyDictionary<string, string?>>>
            { ["accounts"] = [new Dictionary<string, string?> { ["name"] = "Everyday, main", ["note"] = "=SUM(1,1)" }] }));
    }
}
