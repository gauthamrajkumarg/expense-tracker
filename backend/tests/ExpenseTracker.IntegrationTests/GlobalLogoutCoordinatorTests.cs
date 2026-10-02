using ExpenseTracker.Application.Identity;
using Xunit;

namespace ExpenseTracker.IntegrationTests;

public sealed class GlobalLogoutCoordinatorTests
{
    [Fact]
    public async Task RepeatedRevocationPreservesKeycloakThenRedisOrder()
    {
        var revokers = new RecordingRevokers();
        var coordinator = new GlobalLogoutCoordinator(revokers, revokers);
        var identity = new UserIdentity("https://identity.example.test/realms/expense-tracker", "owner-42");
        await coordinator.RevokeAllAsync(identity, CancellationToken.None);
        await coordinator.RevokeAllAsync(identity, CancellationToken.None);
        Assert.Equal(new[] { "keycloak:owner-42", "redis:owner-42", "keycloak:owner-42", "redis:owner-42" }, revokers.Calls);
    }

    [Theory]
    [InlineData("keycloak")]
    [InlineData("redis")]
    public async Task FailureNamesOnlyTheDependencyAndStopsTheSequence(string dependency)
    {
        var revokers = new RecordingRevokers { FailingDependency = dependency };
        var coordinator = new GlobalLogoutCoordinator(revokers, revokers);
        var error = await Assert.ThrowsAsync<GlobalLogoutException>(() => coordinator.RevokeAllAsync(
            new UserIdentity("https://identity.example.test/realms/expense-tracker", "owner-42"), CancellationToken.None));
        Assert.Equal(dependency, error.Category);
        Assert.DoesNotContain("private-token-secret@example.test", error.ToString());
        Assert.Equal(dependency == "keycloak" ? new[] { "keycloak:owner-42" } : new[] { "keycloak:owner-42", "redis:owner-42" }, revokers.Calls);
    }
}
