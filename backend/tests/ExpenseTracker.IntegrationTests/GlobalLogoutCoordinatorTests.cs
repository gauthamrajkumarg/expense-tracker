using ExpenseTracker.Application.Abstractions;
using ExpenseTracker.Application.Identity;
using Xunit;

namespace ExpenseTracker.IntegrationTests;

public sealed class GlobalLogoutCoordinatorTests
{
    private static readonly UserIdentity Identity = new(TestApiFactory.Issuer, "owner-42");

    [Theory]
    [InlineData("keycloak")]
    [InlineData("redis")]
    public async Task CancelledRequestCannotExposeNonCancellationDependencyFaults(string dependency)
    {
        using var cancellation = new CancellationTokenSource();
        var revokers = new InterruptingRevokers(dependency, () =>
        {
            cancellation.Cancel();
            return new IOException("private-dependency-content@example.test");
        });
        var coordinator = new GlobalLogoutCoordinator(revokers, revokers);

        var error = await Assert.ThrowsAsync<GlobalLogoutException>(() => coordinator.RevokeAllAsync(Identity, cancellation.Token));

        Assert.Equal(dependency, error.Category);
        Assert.Null(error.InnerException);
        Assert.DoesNotContain("private-dependency-content@example.test", error.ToString());
        Assert.Equal(dependency == "keycloak" ? new[] { "keycloak" } : new[] { "keycloak", "redis" }, revokers.Calls);
    }

    [Theory]
    [InlineData("keycloak")]
    [InlineData("redis")]
    public async Task GenuineCancellationPropagatesWithoutPrivateDependencyDetails(string dependency)
    {
        using var cancellation = new CancellationTokenSource();
        var revokers = new InterruptingRevokers(dependency, () =>
        {
            cancellation.Cancel();
            return new OperationCanceledException("private-dependency-content@example.test",
                new IOException("private-inner-content"), cancellation.Token);
        });
        var coordinator = new GlobalLogoutCoordinator(revokers, revokers);

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => coordinator.RevokeAllAsync(Identity, cancellation.Token));

        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.Null(error.InnerException);
        Assert.DoesNotContain("private-dependency-content@example.test", error.ToString());
        Assert.DoesNotContain("private-inner-content", error.ToString());
        Assert.Equal(dependency == "keycloak" ? new[] { "keycloak" } : new[] { "keycloak", "redis" }, revokers.Calls);
    }

    [Theory]
    [InlineData("keycloak")]
    [InlineData("redis")]
    public async Task DependencyTimeoutWithoutRequestCancellationIsSanitized(string dependency)
    {
        var revokers = new InterruptingRevokers(dependency, () =>
            new OperationCanceledException("private-dependency-content@example.test", new IOException("private-inner-content")));
        var coordinator = new GlobalLogoutCoordinator(revokers, revokers);

        var error = await Assert.ThrowsAsync<GlobalLogoutException>(() => coordinator.RevokeAllAsync(Identity, CancellationToken.None));

        Assert.Equal(dependency, error.Category);
        Assert.Null(error.InnerException);
        Assert.DoesNotContain("private-dependency-content@example.test", error.ToString());
        Assert.DoesNotContain("private-inner-content", error.ToString());
    }

    [Fact]
    public async Task AlreadyCancelledRequestDoesNotContactDependencies()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var revokers = new RecordingRevokers();
        var coordinator = new GlobalLogoutCoordinator(revokers, revokers);

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => coordinator.RevokeAllAsync(Identity, cancellation.Token));

        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.Null(error.InnerException);
        Assert.Empty(revokers.Calls);
    }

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

internal sealed class InterruptingRevokers(string dependency, Func<Exception> interrupt) : IIdentitySessionRevoker, IWebSessionRevoker
{
    public List<string> Calls { get; } = [];
    Task IIdentitySessionRevoker.RevokeAllAsync(UserIdentity identity, CancellationToken cancellationToken) => Revoke("keycloak");
    Task IWebSessionRevoker.RevokeAllAsync(UserIdentity identity, CancellationToken cancellationToken) => Revoke("redis");
    private Task Revoke(string phase)
    {
        Calls.Add(phase);
        return phase == dependency ? Task.FromException(interrupt()) : Task.CompletedTask;
    }
}
