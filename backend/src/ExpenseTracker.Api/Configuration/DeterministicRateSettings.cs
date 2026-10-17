namespace ExpenseTracker.Api.Configuration;

public static class DeterministicRateSettings
{
    public const string FixtureRelativePath = "Fixtures/exchange-rates.v1.json";

    public static bool IsAllowed(string environmentName) =>
        environmentName is "Development" or "Test" or "Testing" or "IntegrationTest";
}
