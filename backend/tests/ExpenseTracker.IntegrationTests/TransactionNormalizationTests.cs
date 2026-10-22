using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using ExpenseTracker.Application.Transactions;
using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.ExchangeRates;
using ExpenseTracker.Application.Accounts;
using ExpenseTracker.Application.Categories;
using ExpenseTracker.Application.Ledger;
using ExpenseTracker.Testing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace ExpenseTracker.IntegrationTests;

public sealed class TransactionNormalizationTests
{
    [Fact]
    public async Task Application_writes_normalize_after_commit_for_non_http_callers()
    {
        using var factory = new TestApiFactory(); using var client = Client(factory);
        await SetHome(client, "THB");
        var seed = await Create(client, "THB", "2026-10-16");
        var original = await Read(client, seed);
        var accountId = original.GetProperty("accountId").GetGuid(); var categoryId = original.GetProperty("categoryId").GetGuid();
        using var scope = factory.Services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<TransactionService>();
        var owner = new UserIdentity(TestApiFactory.Issuer, "owner");
        var created = await service.CreateAsync(owner, new(Guid.NewGuid(), accountId, categoryId, "expense", "4", new DateOnly(2026, 10, 16)), default);
        var repository = scope.ServiceProvider.GetRequiredService<ITransactionNormalizationRepository>();
        Assert.NotNull(await repository.FindCurrentAsync(owner, created.Id, created.Version, default));
        var updated = await service.UpdateAsync(owner, created.Id, new(accountId, categoryId, "expense", "5", new DateOnly(2026, 10, 16), created.Version), default);
        var current = await repository.FindCurrentAsync(owner, updated.Id, updated.Version, default);
        Assert.NotNull(current); Assert.Equal("5", current.OriginalAmount);
    }

    [Fact]
    public async Task Old_create_receipt_replay_cannot_normalize_new_version_or_replace_new_basis()
    {
        using var factory = new TestApiFactory(); using var client = Client(factory);
        await SetHome(client, "THB");
        var seed = await Create(client, "THB", "2026-10-16");
        var references = await Read(client, seed);
        var accountId = references.GetProperty("accountId").GetGuid(); var categoryId = references.GetProperty("categoryId").GetGuid();
        var body = new { operationId = Guid.NewGuid(), accountId, categoryId, transactionType = "expense", amount = "7", occurredOn = "2026-10-16" };
        using var first = await client.PostAsJsonAsync("/api/transactions", body);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var originalReceipt = await first.Content.ReadAsStringAsync(); var id = (await Json(first)).GetProperty("id").GetGuid();
        var repository = (InMemoryTransactionNormalizationRepository)factory.Services.GetRequiredService<ITransactionNormalizationRepository>();
        var initialCount = repository.Items.Count;
        using var immediateReplay = await client.PostAsJsonAsync("/api/transactions", body);
        Assert.Equal(originalReceipt, await immediateReplay.Content.ReadAsStringAsync());
        Assert.Equal(initialCount, repository.Items.Count);
        using var profile = await client.PutAsJsonAsync("/api/profile", new { displayName = "Fixture", homeCurrency = "USD", version = 2 });
        Assert.Equal(HttpStatusCode.OK, profile.StatusCode);
        using var update = await client.PatchAsJsonAsync($"/api/transactions/{id}", new { accountId, categoryId, transactionType = "expense", amount = "8", occurredOn = "2026-10-16", version = 1 });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        var count = repository.Items.Count;
        using var replay = await client.PostAsJsonAsync("/api/transactions", body);
        Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
        Assert.Equal(originalReceipt, await replay.Content.ReadAsStringAsync());
        Assert.Equal(count, repository.Items.Count);
        using var current = await client.GetAsync($"/api/transactions/{id}");
        var normalization = (await Json(current)).GetProperty("normalization");
        Assert.Equal(2, normalization.GetProperty("transactionVersion").GetInt64());
        Assert.Equal("USD", normalization.GetProperty("targetCurrency").GetString());
        Assert.False(normalization.GetProperty("basisChanged").GetBoolean());
    }

    [Fact]
    public async Task Edit_after_write_commit_before_normalization_cannot_snapshot_wrong_version()
    {
        using var factory = new TestApiFactory(); using var client = Client(factory);
        await SetHome(client, "THB");
        var seed = await Create(client, "THB", "2026-10-16");
        var references = await Read(client, seed);
        var accountId = references.GetProperty("accountId").GetGuid(); var categoryId = references.GetProperty("categoryId").GetGuid();
        using var scope = factory.Services.CreateScope();
        var services = scope.ServiceProvider;
        var barrier = new AfterCommitBarrier(services.GetRequiredService<ITransactionNormalizationAccess>());
        var writer = new TransactionService(services.GetRequiredService<ITransactionRepository>(),
            services.GetRequiredService<IFinancialAccountRepository>(), services.GetRequiredService<ICategoryRepository>(),
            services.GetRequiredService<ILedgerWriteCoordinator>(), services.GetRequiredService<TimeProvider>(), barrier);
        var owner = new UserIdentity(TestApiFactory.Issuer, "owner"); var operation = Guid.NewGuid();
        var pending = writer.CreateAsync(owner, new(operation, accountId, categoryId, "expense", "7", new DateOnly(2026, 10, 16)), default);
        await barrier.Reached.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var changed = await services.GetRequiredService<TransactionService>().UpdateAsync(owner, barrier.TransactionId,
            new(accountId, categoryId, "expense", "8", new DateOnly(2026, 10, 16), 1), default);
        barrier.Release.TrySetResult();
        var created = await pending;
        Assert.Equal(1, created.Version); Assert.Equal(2, changed.Version);
        var snapshots = (InMemoryTransactionNormalizationRepository)services.GetRequiredService<ITransactionNormalizationRepository>();
        Assert.DoesNotContain(snapshots.Items, x => x.OperationId == operation);
        Assert.Equal("8", (await snapshots.FindCurrentAsync(owner, created.Id, 2, default))!.OriginalAmount);
    }

    private const string Rates = """
        {"dataSetVersion":"v1","rates":[
          {"sourceCurrency":"USD","targetCurrency":"THB","effectiveDate":"2026-10-16","status":"available","rate":"35.25"},
          {"sourceCurrency":"GBP","targetCurrency":"THB","effectiveDate":"2026-10-16","status":"stale","rate":"42.1","reason":"rate_stale"},
          {"sourceCurrency":"JPY","targetCurrency":"THB","effectiveDate":"2026-10-16","status":"unavailable","reason":"rate_missing"}
        ]}
        """;

    [Fact]
    public async Task Ledger_preserves_originals_and_distinguishes_all_rate_statuses_and_changed_basis()
    {
        using var factory = new TestApiFactory(rateFixture: Rates); using var client = Client(factory);
        await SetHome(client, "THB");
        var ids = new Dictionary<string, Guid>();
        foreach (var currency in new[] { "USD", "GBP", "JPY", "THB" }) ids[currency] = await Create(client, currency, "2026-10-16");
        foreach (var (currency, status) in new[] { ("USD", "available"), ("GBP", "stale"), ("JPY", "unavailable"), ("THB", "same_currency") })
        {
            using var read = await client.GetAsync($"/api/transactions/{ids[currency]}");
            Assert.Equal(HttpStatusCode.OK, read.StatusCode);
            var item = await Json(read); Assert.Equal("12.34", item.GetProperty("amount").GetString());
            Assert.Equal(currency, item.GetProperty("currency").GetString());
            var normalization = item.GetProperty("normalization");
            Assert.Equal(status, normalization.GetProperty("status").GetString());
            Assert.Equal(currency, normalization.GetProperty("sourceCurrency").GetString());
            Assert.Equal("THB", normalization.GetProperty("targetCurrency").GetString());
            Assert.Equal("12.34", normalization.GetProperty("originalAmount").GetString());
            Assert.False(normalization.GetProperty("basisChanged").GetBoolean());
            if (status is "stale" or "unavailable") Assert.Equal(JsonValueKind.Null, normalization.GetProperty("normalizedAmount").ValueKind);
        }
        using var usd = await client.GetAsync($"/api/transactions/{ids["USD"]}");
        Assert.Equal("434.98", (await Json(usd)).GetProperty("normalization").GetProperty("normalizedAmount").GetString());
        using var profile = await client.PutAsJsonAsync("/api/profile", new { displayName = "Fixture", homeCurrency = "USD", version = 2 });
        Assert.Equal(HttpStatusCode.OK, profile.StatusCode);
        using var changed = await client.GetAsync($"/api/transactions/{ids["USD"]}");
        var prior = (await Json(changed)).GetProperty("normalization");
        Assert.True(prior.GetProperty("basisChanged").GetBoolean());
        Assert.Equal("THB", prior.GetProperty("targetCurrency").GetString());
    }

    [Fact]
    public async Task Recalculation_replay_and_continuation_are_stable_and_owner_bound()
    {
        using var factory = new TestApiFactory(); using var client = Client(factory); using var other = Client(factory, "other");
        await SetHome(client, "THB"); await SetHome(other, "THB");
        await Create(client, "THB", "2026-10-16"); await Create(client, "THB", "2026-10-15");
        var operation = Guid.NewGuid(); var body = new { operationId = operation, limit = 1 };
        using var first = await client.PostAsJsonAsync("/api/transactions/normalizations/recalculate", body);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var page = await Json(first); var cursor = page.GetProperty("nextCursor").GetString();
        Assert.NotNull(cursor); Assert.Equal(1, page.GetProperty("sameCurrency").GetInt32());
        var repository = (InMemoryTransactionNormalizationRepository)factory.Services.GetRequiredService<ITransactionNormalizationRepository>();
        var count = repository.Items.Count;
        using var replay = await client.PostAsJsonAsync("/api/transactions/normalizations/recalculate", body);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal(cursor, (await Json(replay)).GetProperty("nextCursor").GetString());
        Assert.Equal(count, repository.Items.Count);
        using var foreign = await other.PostAsJsonAsync("/api/transactions/normalizations/recalculate", new { operationId = operation, cursor, limit = 1 });
        Assert.Equal(HttpStatusCode.BadRequest, foreign.StatusCode);
        using var second = await client.PostAsJsonAsync("/api/transactions/normalizations/recalculate", new { operationId = operation, cursor, limit = 1 });
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(1, (await Json(second)).GetProperty("sameCurrency").GetInt32());
        Assert.Equal(JsonValueKind.Null, (await Json(second)).GetProperty("nextCursor").ValueKind);
    }

    [Fact]
    public async Task Partial_failure_retries_without_duplicates_and_original_update_remains_readable()
    {
        using var factory = new TestApiFactory(); using var client = Client(factory);
        await SetHome(client, "THB");
        var first = await Create(client, "THB", "2026-10-16");
        var second = await Create(client, "THB", "2026-10-15");
        var repository = (InMemoryTransactionNormalizationRepository)factory.Services.GetRequiredService<ITransactionNormalizationRepository>();
        repository.BeforeAppend = snapshot => snapshot.TransactionId == second ? throw new InvalidOperationException("private storage detail") : Task.CompletedTask;
        var operation = Guid.NewGuid();
        using var partial = await client.PostAsJsonAsync("/api/transactions/normalizations/recalculate", new { operationId = operation, limit = 2 });
        Assert.Equal(HttpStatusCode.OK, partial.StatusCode);
        var page = await Json(partial); Assert.Equal(1, page.GetProperty("sameCurrency").GetInt32()); Assert.Equal(1, page.GetProperty("failed").GetInt32());
        var count = repository.Items.Count;
        repository.BeforeAppend = null;
        using var retry = await client.PostAsJsonAsync("/api/transactions/normalizations/recalculate", new { operationId = operation, limit = 2 });
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        Assert.Equal(2, (await Json(retry)).GetProperty("sameCurrency").GetInt32());
        Assert.Equal(count + 1, repository.Items.Count);
        repository.BeforeAppend = _ => throw new InvalidOperationException("private storage detail");
        using var update = await client.PatchAsJsonAsync($"/api/transactions/{first}", new { accountId = (await Read(client, first)).GetProperty("accountId").GetGuid(), categoryId = (await Read(client, first)).GetProperty("categoryId").GetGuid(), transactionType = "expense", amount = "13", occurredOn = "2026-10-16", version = 1 });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        var changed = await Json(update); Assert.Equal("13", changed.GetProperty("amount").GetString());
        Assert.Equal(2, changed.GetProperty("version").GetInt64());
        Assert.Equal(JsonValueKind.Null, changed.GetProperty("normalization").ValueKind);
        using var read = await client.GetAsync($"/api/transactions/{first}");
        Assert.Equal("13", (await Json(read)).GetProperty("amount").GetString());
        Assert.Equal(JsonValueKind.Null, (await Json(read)).GetProperty("normalization").ValueKind);
    }

    [Fact]
    public async Task Canceled_recalculation_stops_before_snapshot_append_and_leaves_original_readable()
    {
        var provider = new WaitingProvider();
        using var baseFactory = new TestApiFactory();
        using var factory = baseFactory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IHistoricalExchangeRateProvider>();
            services.AddSingleton<IHistoricalExchangeRateProvider>(provider);
        }));
        using var client = Client(factory.CreateClient());
        var id = await Create(client, "THB", "2026-10-16");
        await SetHome(client, "USD");
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var request = client.PostAsJsonAsync("/api/transactions/normalizations/recalculate", new { operationId = Guid.NewGuid(), limit = 1 }, cancellation.Token);
        await provider.Started.Task.WaitAsync(TimeSpan.FromSeconds(3)); cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
        await provider.Cancelled.Task.WaitAsync(TimeSpan.FromSeconds(3));
        using var read = await client.GetAsync($"/api/transactions/{id}");
        Assert.Equal("12.34", (await Json(read)).GetProperty("amount").GetString());
        Assert.Equal(JsonValueKind.Null, (await Json(read)).GetProperty("normalization").ValueKind);
    }

    [Fact]
    public async Task Recalculation_exposes_same_currency_provenance_on_owned_list_and_read()
    {
        using var factory = new TestApiFactory(); using var client = Client(factory);
        await SetHome(client, "THB");
        var id = await Create(client, "THB", "2026-10-16");
        using var recalculate = await client.PostAsJsonAsync("/api/transactions/normalizations/recalculate", new { operationId = Guid.NewGuid(), limit = 1 });
        Assert.Equal(HttpStatusCode.OK, recalculate.StatusCode);
        var counts = await Json(recalculate);
        Assert.Equal(1, counts.GetProperty("sameCurrency").GetInt32());
        Assert.Equal("THB", counts.GetProperty("targetCurrency").GetString());
        Assert.Equal(JsonValueKind.Null, counts.GetProperty("nextCursor").ValueKind);
        using var read = await client.GetAsync($"/api/transactions/{id}");
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        var item = await Json(read);
        Assert.Equal("12.34", item.GetProperty("amount").GetString());
        var normalization = item.GetProperty("normalization");
        Assert.Equal("same_currency", normalization.GetProperty("status").GetString());
        Assert.Equal("12.34", normalization.GetProperty("normalizedAmount").GetString());
        Assert.Equal("1", normalization.GetProperty("rate").GetString());
        Assert.True(normalization.GetProperty("transactionVersionCurrent").GetBoolean());
        using var list = await client.GetAsync("/api/transactions");
        Assert.Equal("same_currency", (await Json(list)).GetProperty("items")[0].GetProperty("normalization").GetProperty("status").GetString());
    }

    [Fact]
    public async Task Recalculation_rejects_anonymous_cross_owner_and_invalid_requests()
    {
        using var factory = new TestApiFactory(); using var owner = Client(factory); using var other = Client(factory, "other"); using var anonymous = factory.CreateClient();
        await SetHome(owner, "THB"); await SetHome(other, "THB");
        var id = await Create(owner, "THB", "2026-10-16");
        using var denied = await anonymous.PostAsJsonAsync("/api/transactions/normalizations/recalculate", new { operationId = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        using var hidden = await other.GetAsync($"/api/transactions/{id}");
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        foreach (var body in new[] { "{}", "{\"operationId\":\"00000000-0000-0000-0000-000000000000\"}", "{\"operationId\":\"" + Guid.NewGuid() + "\",\"limit\":101}", "{\"operationId\":\"" + Guid.NewGuid() + "\",\"limit\":0}", "{\"operationId\":\"" + Guid.NewGuid() + "\",\"cursor\":\"private\"}", "{\"operationId\":\"" + Guid.NewGuid() + "\",\"ownerId\":\"other\"}" })
        {
            using var invalid = await owner.PostAsync("/api/transactions/normalizations/recalculate", new StringContent(body, System.Text.Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        }
        using var expired = Client(factory, expired: true);
        using var unauthorized = await expired.PostAsJsonAsync("/api/transactions/normalizations/recalculate", new { operationId = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
    }

    [Fact]
    public async Task Recalculation_rate_limit_returns_retry_after_and_isolates_other_owners_and_routes()
    {
        using var factory = new TestApiFactory(); using var client = Client(factory); using var other = Client(factory, "other");
        await SetHome(client, "THB"); await SetHome(other, "THB");
        const string route = "/api/transactions/normalizations/recalculate";
        for (var i = 0; i < 20; i++)
        {
            using var response = await client.PostAsJsonAsync(route, new { operationId = Guid.NewGuid(), limit = 1 });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        using var limited = await client.PostAsJsonAsync(route, new { operationId = Guid.NewGuid(), limit = 1 });
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.NotNull(limited.Headers.RetryAfter?.Delta);
        Assert.InRange(limited.Headers.RetryAfter.Delta.Value.TotalSeconds, 1, 60);
        using var fresh = await other.PostAsJsonAsync(route, new { operationId = Guid.NewGuid(), limit = 1 });
        Assert.Equal(HttpStatusCode.OK, fresh.StatusCode);
        using var list = await client.GetAsync("/api/transactions");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
    }

    private static async Task<JsonElement> Read(HttpClient client, Guid id)
    { using var response = await client.GetAsync($"/api/transactions/{id}"); Assert.Equal(HttpStatusCode.OK, response.StatusCode); return await Json(response); }

    private static async Task SetHome(HttpClient client, string currency)
    {
        using var response = await client.PutAsJsonAsync("/api/profile", new { displayName = "Fixture", homeCurrency = currency, version = 1 });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
    private static async Task<Guid> Create(HttpClient client, string currency, string date)
    {
        using var account = await client.PostAsJsonAsync("/api/accounts", new { name = $"Wallet {currency} {date}", type = "cash", currency, openingBalance = "0" });
        using var category = await client.PostAsJsonAsync("/api/categories", new { name = $"Food {currency} {date}", transactionType = "expense" });
        Assert.Equal(HttpStatusCode.Created, account.StatusCode); Assert.Equal(HttpStatusCode.Created, category.StatusCode);
        using var created = await client.PostAsJsonAsync("/api/transactions", new { operationId = Guid.NewGuid(), accountId = (await Json(account)).GetProperty("id").GetGuid(), categoryId = (await Json(category)).GetProperty("id").GetGuid(), transactionType = "expense", amount = "12.34", occurredOn = date });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode); return (await Json(created)).GetProperty("id").GetGuid();
    }
    private static async Task<JsonElement> Json(HttpResponseMessage response)
    { using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync()); return doc.RootElement.Clone(); }
    private static HttpClient Client(TestApiFactory factory, string subject = "owner", bool expired = false) => Client(factory.CreateClient(), subject, expired);
    private static HttpClient Client(HttpClient client, string subject = "owner", bool expired = false)
    {
        var token = new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(issuer: TestApiFactory.Issuer, audience: TestApiFactory.Audience,
            claims: [new Claim("sub", subject)], notBefore: DateTime.UtcNow.AddMinutes(expired ? -15 : -1), expires: DateTime.UtcNow.AddMinutes(expired ? -10 : 15),
            signingCredentials: new SigningCredentials(TestApiFactory.SigningKey, SecurityAlgorithms.RsaSha256)));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token); return client;
    }

    private sealed class WaitingProvider : IHistoricalExchangeRateProvider
    {
        public string Provider => "test-provider";
        public string DataSetVersion => "v1";
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Cancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<HistoricalRateResult> GetAsync(HistoricalRateRequest request, CancellationToken cancellationToken)
        {
            Started.TrySetResult();
            try { await Task.Delay(Timeout.Infinite, cancellationToken); }
            finally { Cancelled.TrySetResult(); }
            throw new InvalidOperationException();
        }
    }

    private sealed class AfterCommitBarrier(ITransactionNormalizationAccess inner) : ITransactionNormalizationAccess
    {
        public TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Guid TransactionId { get; private set; }
        public Task<TransactionNormalizationSnapshot> NormalizeAsync(UserIdentity owner, Guid transactionId, Guid operationId, CancellationToken cancellationToken) =>
            inner.NormalizeAsync(owner, transactionId, operationId, cancellationToken);
        public Task<TransactionNormalizationView?> GetCurrentAsync(UserIdentity owner, Guid transactionId, CancellationToken cancellationToken) =>
            inner.GetCurrentAsync(owner, transactionId, cancellationToken);
        public async Task<TransactionNormalizationSnapshot?> NormalizeVersionAsync(UserIdentity owner, Guid transactionId,
            long expectedVersion, Guid operationId, CancellationToken cancellationToken)
        {
            TransactionId = transactionId; Reached.TrySetResult();
            await Release.Task.WaitAsync(cancellationToken);
            return await inner.NormalizeVersionAsync(owner, transactionId, expectedVersion, operationId, cancellationToken);
        }
    }
}
