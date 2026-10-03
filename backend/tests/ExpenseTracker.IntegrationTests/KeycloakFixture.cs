using System.Diagnostics;
using System.Text.Json;
using ExpenseTracker.Application.Abstractions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace ExpenseTracker.IntegrationTests;

public sealed class LiveAuthFactAttribute : FactAttribute
{
    public LiveAuthFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("AUTH_LIVE_TESTS") == "1") return;
        // Auto runs use cached images only; ordinary unit gates never pull images.
        if (!KeycloakFixture.CommandAvailable("docker", "info"))
            Skip = "Docker CLI/engine unavailable; real Keycloak/PostgreSQL/Redis checks not run";
        else if (!KeycloakFixture.CommandAvailable("docker", "compose", "version"))
            Skip = "Docker Compose unavailable; real identity checks not run";
        else if (new[] { "quay.io/keycloak/keycloak:26.6.3", "postgres:17.11-bookworm", "redis:8.2.7-alpine" }
            .Any(image => !KeycloakFixture.CommandAvailable("docker", "image", "inspect", image)))
            Skip = "Pinned identity images not cached; AUTH_LIVE_TESTS=1 explicitly enables pulls and requires startup";
    }
}

internal sealed class KeycloakFixture : IAsyncDisposable
{
    private readonly Process worker;
    private readonly string root;
    private readonly string project;
    private IReadOnlyDictionary<string, string?> configuration = new Dictionary<string, string?>();
    public string Issuer => configuration["Authentication:Issuer"]!;
    public string RedisConnection => configuration["ConnectionStrings:redis"]!;
    private KeycloakFixture(Process worker, string root, string project)
    {
        this.worker = worker;
        this.root = root;
        this.project = project;
    }

    internal static bool CommandAvailable(string executable, params string[] arguments)
    {
        try
        {
            var start = new ProcessStartInfo(executable) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            foreach (var argument in arguments) start.ArgumentList.Add(argument);
            using var process = Process.Start(start)!;
            _ = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(10_000)) { process.Kill(entireProcessTree: true); return false; }
            return process.ExitCode == 0;
        }
        catch { return false; }
    }

    public static async Task<KeycloakFixture> StartAsync()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "compose.yaml"))) directory = directory.Parent;
        if (directory is null) throw new InvalidOperationException("Identity fixture repository unavailable");
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("AUTH_TEST_PYTHON") ?? "python")
        {
            WorkingDirectory = directory.FullName,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        start.ArgumentList.Add(Path.Combine(directory.FullName, "scripts", "auth_provider_fixture.py"));
        start.Environment["PYTHONDONTWRITEBYTECODE"] = "1";
        var project = "et-auth-" + Guid.NewGuid().ToString("N");
        start.Environment["AUTH_FIXTURE_PROJECT"] = project;
        var fixture = new KeycloakFixture(Process.Start(start) ?? throw new InvalidOperationException("Identity fixture process unavailable"), directory.FullName, project);
        // Captured output is a private protocol, never logger/test output.
        _ = fixture.worker.StandardError.ReadToEndAsync();
        try
        {
            var payload = await fixture.ReadAsync(TimeSpan.FromSeconds(190));
            fixture.configuration = payload.GetProperty("configuration").Deserialize<Dictionary<string, string?>>()!;
            return fixture;
        }
        catch
        {
            try { await fixture.DisposeAsync(); } catch { /* Fixed startup category below; no private protocol output. */ }
            throw new InvalidOperationException("Disposable identity startup failed; live mode requires usable Docker, Compose, Python and images");
        }
    }

    public async Task<JsonElement> CommandAsync(string command, string? value = null)
    {
        try
        {
            await worker.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new { command, value }));
            await worker.StandardInput.FlushAsync();
            return await ReadAsync(TimeSpan.FromSeconds(140));
        }
        catch { throw new InvalidOperationException("Live identity operation failed"); }
    }

    private async Task<JsonElement> ReadAsync(TimeSpan timeout)
    {
        var line = await worker.StandardOutput.ReadLineAsync().WaitAsync(timeout);
        using var json = JsonDocument.Parse(line ?? "{}");
        if (json.RootElement.TryGetProperty("error", out _)) throw new InvalidOperationException("Live identity operation failed");
        return json.RootElement.Clone();
    }

    public WebApplicationFactory<Program> CreateApi(string? setting = null, string? value = null) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(configuration);
                if (setting is not null) config.AddInMemoryCollection(new Dictionary<string, string?> { [setting] = value });
            });
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IDataStoreReadiness>();
                services.AddSingleton<IDataStoreReadiness>(new HealthyStore());
                services.AddSingleton<IStartupFilter, TestApiFactory.ProtectedEndpointStartupFilter>();
                // No bearer/discovery/key replacement: production JWT/JWKS pipeline.
            });
        });

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (!worker.HasExited)
            {
                await worker.StandardInput.WriteLineAsync("{\"command\":\"stop\"}");
                await worker.StandardInput.FlushAsync();
                await worker.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(40));
            }
            if (worker.ExitCode != 0) throw new InvalidOperationException("Disposable identity cleanup failed");
        }
        catch
        {
            if (!worker.HasExited) worker.Kill(entireProcessTree: true);
            // Even a hung/killed Python worker cannot leave its Compose project
            // unmanaged. Only this generated project is targeted, never a user stack.
            var cleanup = new ProcessStartInfo("docker")
            {
                WorkingDirectory = root,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            foreach (var argument in new[] { "compose", "--env-file", ".env.example", "--project-name", project, "down", "--remove-orphans", "--volumes" })
                cleanup.ArgumentList.Add(argument);
            try
            {
                using var process = Process.Start(cleanup)!;
                _ = process.StandardOutput.ReadToEndAsync();
                _ = process.StandardError.ReadToEndAsync();
                try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30)); }
                catch { if (!process.HasExited) process.Kill(entireProcessTree: true); throw; }
                if (process.ExitCode != 0) throw new InvalidOperationException();
            }
            catch { throw new InvalidOperationException("Disposable identity cleanup failed; inspect only the fixture project"); }
        }
        finally { worker.Dispose(); }
    }

    private sealed class HealthyStore : IDataStoreReadiness
    {
        public Task<bool> CheckAsync(CancellationToken cancellationToken) => Task.FromResult(true);
    }
}
