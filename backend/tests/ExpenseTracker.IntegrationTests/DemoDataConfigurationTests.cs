using ExpenseTracker.Application.Accounts;
using ExpenseTracker.Application.DemoData;
using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Profiles;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ExpenseTracker.IntegrationTests;

public sealed class DemoDataConfigurationTests
{
    [Theory]
    [InlineData("Production", "true")]
    [InlineData("Staging", "true")]
    [InlineData("Preview", "true")]
    [InlineData("development", "true")]
    [InlineData("Production", "garbage")]
    [InlineData("Development", "1")]
    [InlineData("Test", "")]
    public void Startup_rejects_private_enable_in_disallowed_environment_or_invalid_flag(string environment, string flag)
    {
        using var root = new TestApiFactory(configuration: Configuration(flag));
        using var factory = root.WithWebHostBuilder(builder => builder.UseEnvironment(environment));
        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        Assert.Contains("Demo", error.ToString());
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Test")]
    [InlineData("Testing")]
    [InlineData("IntegrationTest")]
    public void Explicit_private_opt_in_registers_seeder_only_in_allowed_environments(string environment)
    {
        using var root = new TestApiFactory(configuration: Configuration("true"));
        using var factory = root.WithWebHostBuilder(builder => builder.UseEnvironment(environment));
        using var client = factory.CreateClient();
        using var scope = factory.Services.CreateScope();
        Assert.IsType<DemoDataSeeder>(scope.ServiceProvider.GetRequiredService<IDemoDataSeeder>());
    }

    [Theory]
    [InlineData("Development", null)]
    [InlineData("Test", null)]
    [InlineData("Production", null)]
    [InlineData("Development", "false")]
    [InlineData("Production", "false")]
    public async Task Missing_or_disabled_private_flag_ignores_public_flags_and_preserves_empty_onboarding(string environment, string? flag)
    {
        var configuration = Configuration(flag);
        configuration["NEXT_PUBLIC_DEMO_DATA_ENABLED"] = "true";
        configuration["NEXT_PUBLIC_DemoData__Enabled"] = "true";
        configuration["VITE_DEMO_DATA_ENABLED"] = "true";
        using var root = new TestApiFactory(configuration: configuration);
        using var factory = root.WithWebHostBuilder(builder => builder.UseEnvironment(environment));
        using var client = factory.CreateClient();
        using var scope = factory.Services.CreateScope();
        var services = scope.ServiceProvider;
        var owner = new UserIdentity("issuer", "owner");
        var profiles = services.GetRequiredService<UserProfileService>();
        Assert.Null((await profiles.GetOrCreateAsync(owner, default)).HomeCurrency);
        await profiles.UpdateAsync(owner, new("Owner", "EUR", 1), default);
        Assert.Empty(await services.GetRequiredService<FinancialAccountService>().ListAsync(owner, true, default));
    }

    private static Dictionary<string, string?> Configuration(string? flag) => new()
    {
        ["MongoDb:ConnectionString"] = "mongodb://localhost:27017",
        ["MongoDb:DatabaseName"] = "demo_configuration_test",
        ["DemoData:Enabled"] = flag
    };
}
