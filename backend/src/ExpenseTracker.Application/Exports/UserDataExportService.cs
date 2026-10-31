using System.IO.Compression;
using System.Text;
using System.Text.Json;
using ExpenseTracker.Application.Identity;

namespace ExpenseTracker.Application.Exports;

public sealed class UserDataExportService(IUserDataExportReader reader, TimeProvider clock)
{
    public async Task<byte[]> CreateAsync(UserIdentity owner, CancellationToken ct)
    {
        var data = await reader.ReadAsync(owner, ct);
        await using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
        {
            foreach (var file in data.Files.OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                ct.ThrowIfCancellationRequested();
                var entry = zip.CreateEntry(file.Key + ".csv", CompressionLevel.Fastest);
                await using var stream = entry.Open();
                await using var writer = new StreamWriter(stream, new UTF8Encoding(false));
                var headers = file.Value.SelectMany(x => x.Keys).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
                await writer.WriteLineAsync(string.Join(',', headers.Select(Cell)));
                foreach (var row in file.Value) await writer.WriteLineAsync(string.Join(',', headers.Select(key => Cell(row.GetValueOrDefault(key)))));
            }
            var manifest = zip.CreateEntry("manifest.json");
            await using var manifestStream = manifest.Open();
            await JsonSerializer.SerializeAsync(manifestStream, new
            {
                schemaVersion = 1,
                exportedAt = clock.GetUtcNow(),
                data.HomeCurrency,
                files = data.Files.ToDictionary(x => x.Key + ".csv", x => x.Value.Count)
            }, cancellationToken: ct);
        }
        return output.ToArray();
    }
    private static string Cell(string? value)
    {
        value ??= "";
        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@') value = "'" + value;
        return value.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? '"' + value.Replace("\"", "\"\"") + '"' : value;
    }
}
