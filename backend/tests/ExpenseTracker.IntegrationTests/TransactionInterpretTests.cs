using System.Collections.Concurrent;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Transactions;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace ExpenseTracker.IntegrationTests;

public sealed class TransactionInterpretTests
{
    private const string Route = "/api/transactions/interpret";
    [Theory]
    [InlineData("spent 1,234.50 THB at Coffee on yesterday", "en-US", "1234.5", "2026-10-10", "rule")]
    [InlineData("spent 1.234,50 THB on 10.10.2026", "de-DE", "1234.5", "2026-10-10", "explicit")]
    [InlineData("spent 12 THB on 10/11/2026", "en-US", "12", "2026-10-11", "explicit")]
    [InlineData("spent 12 THB on 11/10/2026", "en-GB", "12", "2026-10-11", "explicit")]
    [InlineData("spent 12 THB on today", null, "12", "2026-10-11", "rule")]
    public async Task Context_and_documented_locale_grammar_are_exact(string text, string? locale, string amount, string date, string source)
    {
        using var factory = new TestApiFactory(); using var client = Client(factory.CreateClient());
        using var account = await client.PostAsJsonAsync("/api/accounts", new { name = "Wallet", type = "cash", currency = "THB", openingBalance = "0" });
        using var json = JsonDocument.Parse(await account.Content.ReadAsStringAsync()); var id = json.RootElement.GetProperty("id").GetString();
        using var result = await client.PostAsJsonAsync(Route, new { text, locale, localDate = "2026-10-11", preferredAccountId = id });
        Assert.Equal(HttpStatusCode.OK, result.StatusCode); var draft = await result.Content.ReadFromJsonAsync<TransactionDraft>();
        Assert.False(draft!.Unsupported); Assert.True(draft.RequiresReview); Assert.Equal(amount, draft.Amount.Value); Assert.Equal(date, draft.OccurredOn.Value); Assert.Equal(source, draft.OccurredOn.Source);
        Assert.Equal(id, draft.AccountId.Value); Assert.Equal("default", draft.AccountId.Source); Assert.NotNull(draft.AccountId.Warning);
        if (text.Contains("Coffee", StringComparison.Ordinal)) { Assert.Equal("00000000-0000-0000-0000-000000000002", draft.CategoryId.Value); Assert.Equal("rule", draft.CategoryId.Source); Assert.NotNull(draft.CategoryId.Warning); }
    }

    [Theory]
    [InlineData("on 2026-10-06", "occurredOn", "2026-10-06")]
    [InlineData("at Cafe", "merchant", "Cafe")]
    [InlineData("account: Wallet", "accountId", null)]
    public async Task Standalone_partial_clauses_are_supported(string text, string field, string? expected)
    {
        using var factory = new TestApiFactory(); using var client = Client(factory.CreateClient());
        using var account = await client.PostAsJsonAsync("/api/accounts", new { name = "Wallet", type = "cash", currency = "THB", openingBalance = "0" });
        using var a = JsonDocument.Parse(await account.Content.ReadAsStringAsync());
        using var result = await client.PostAsJsonAsync(Route, new { text });
        using var json = JsonDocument.Parse(await result.Content.ReadAsStringAsync()); var draft = json.RootElement;
        Assert.False(draft.GetProperty("unsupported").GetBoolean()); Assert.Equal(expected ?? a.RootElement.GetProperty("id").GetString(), draft.GetProperty(field).GetProperty("value").GetString());
        Assert.Equal(JsonValueKind.Null, draft.GetProperty("amount").GetProperty("value").ValueKind);
    }
    [Fact]
    public async Task Interpretation_requires_authentication_and_never_creates_transactions()
    {
        using var factory = new TestApiFactory(); using var anonymous = factory.CreateClient();
        using var denied = await anonymous.PostAsJsonAsync(Route, new { text = "spent 12 THB" });
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        using var client = Client(factory.CreateClient());
        using var result = await client.PostAsJsonAsync(Route, new { text = "spent 12 THB on 2026-10-06" });
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        var draft = await result.Content.ReadFromJsonAsync<TransactionDraft>();
        Assert.Equal("12", draft!.Amount.Value); Assert.True(draft.RequiresReview);
        Assert.Contains("no-store", result.Headers.CacheControl!.ToString());
        using var list = await client.GetAsync("/api/transactions");
        using var json = JsonDocument.Parse(await list.Content.ReadAsStringAsync());
        Assert.Empty(json.RootElement.GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task Invalid_and_oversized_bodies_are_bounded_safe_problem_details()
    {
        using var factory = new TestApiFactory(); using var client = Client(factory.CreateClient());
        foreach (var body in new[] { "{}", "null", "{\"text\":null}", "{\"text\":\" \"}", "{\"text\":123}", "{private-amount-87.654321", JsonSerializer.Serialize(new { text = new string('x', 501) }), new string('x', 4097) })
        {
            using var result = await client.PostAsync(Route, new StringContent(body, Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.BadRequest, result.StatusCode);
            Assert.Equal("application/problem+json", result.Content.Headers.ContentType?.MediaType);
            var error = await result.Content.ReadAsStringAsync();
            Assert.DoesNotContain("87.654321", error); Assert.DoesNotContain("private", error); Assert.DoesNotContain("exception", error.ToLowerInvariant());
        }
    }

    [Fact]
    public async Task Unsupported_entries_and_bounded_incomplete_text_return_safe_partial_drafts()
    {
        using var factory = new TestApiFactory(); using var client = Client(factory.CreateClient());
        foreach (var text in new[] { "transfer $12", new string('a', 500) })
        {
            using var result = await client.PostAsJsonAsync(Route, new { text });
            Assert.Equal(HttpStatusCode.OK, result.StatusCode);
            var draft = await result.Content.ReadFromJsonAsync<TransactionDraft>();
            Assert.True(draft!.RequiresReview); Assert.True(draft.Unsupported); Assert.Null(draft.Amount.Value);
        }
        using var incomplete = await client.PostAsJsonAsync(Route, new { text = "expense" });
        Assert.Equal(HttpStatusCode.OK, incomplete.StatusCode);
        var partial = await incomplete.Content.ReadFromJsonAsync<TransactionDraft>(); Assert.Null(partial!.Amount.Value); Assert.True(partial.RequiresReview);
    }

    [Fact]
    public async Task Streaming_body_without_content_length_is_also_bounded()
    {
        using var factory = new TestApiFactory(); using var client = Client(factory.CreateClient());
        using var result = await client.PostAsync(Route, new UnknownLengthContent());
        Assert.Equal(HttpStatusCode.BadRequest, result.StatusCode);
        Assert.Equal("application/problem+json", result.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Currency_tokens_in_optional_tails_are_unsupported_and_never_create()
    {
        using var factory = new TestApiFactory(); using var client = Client(factory.CreateClient());
        foreach (var text in new[]
        {
            "spent 12 THB at Cafe USD on 2026-10-06 account: Wallet category: Dining",
            "spent 12 THB account: Wallet USD", "spent 12 THB category: Dining EUR",
            "spent 12 THB at Cafe €", "spent 12 THB account: Wallet ¥", "spent 12 THB category: Dining £"
        })
        {
            using var result = await client.PostAsJsonAsync(Route, new { text });
            Assert.Equal(HttpStatusCode.OK, result.StatusCode);
            var draft = await result.Content.ReadFromJsonAsync<TransactionDraft>();
            Assert.True(draft!.RequiresReview); Assert.True(draft.Unsupported);
            Assert.Null(draft.Currency.Value); Assert.Equal("unresolved", draft.Currency.Source); Assert.Equal("none", draft.Currency.Confidence);
            Assert.NotNull(draft.Currency.Warning); Assert.Null(draft.AccountId.Value); Assert.Null(draft.CategoryId.Value);
        }
        using var list = await client.GetAsync("/api/transactions"); using var json = JsonDocument.Parse(await list.Content.ReadAsStringAsync());
        Assert.Empty(json.RootElement.GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task Rate_limit_is_independent_per_owner_and_does_not_limit_manual_creation_routes()
    {
        using var factory = new TestApiFactory(); using var client = Client(factory.CreateClient());
        for (var i = 0; i < 20; i++)
        {
            using var result = await client.PostAsJsonAsync(Route, new { text = "spent 12 THB" });
            Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        }
        using var limited = await client.PostAsJsonAsync(Route, new { text = "spent 12 THB" });
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.NotNull(limited.Headers.RetryAfter);
        using var list = await client.GetAsync("/api/transactions"); Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        using var other = Client(factory.CreateClient(), "other");
        using var fresh = await other.PostAsJsonAsync(Route, new { text = "spent 12 THB" }); Assert.Equal(HttpStatusCode.OK, fresh.StatusCode);
    }

    [Fact]
    public async Task History_suggestions_cannot_leak_between_owners_and_preview_is_not_persisted()
    {
        using var factory = new TestApiFactory(); using var client = Client(factory.CreateClient());
        using var account = await client.PostAsJsonAsync("/api/accounts", new { name = "Wallet", type = "cash", currency = "THB", openingBalance = "0" });
        using var category = await client.PostAsJsonAsync("/api/categories", new { name = "Dining", transactionType = "expense" });
        using var a = JsonDocument.Parse(await account.Content.ReadAsStringAsync()); using var c = JsonDocument.Parse(await category.Content.ReadAsStringAsync());
        var aid = a.RootElement.GetProperty("id").GetGuid(); var cid = c.RootElement.GetProperty("id").GetGuid();
        using var create = await client.PostAsJsonAsync("/api/transactions", new { operationId = Guid.NewGuid(), accountId = aid, categoryId = cid, transactionType = "expense", amount = "1", occurredOn = "2026-10-06", merchant = "  CAFE  ", note = "Receipt" });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        using var result = await client.PostAsJsonAsync(Route, new { text = "spent 12 THB at Cafe on 2026-10-06" });
        var draft = await result.Content.ReadFromJsonAsync<TransactionDraft>(); Assert.Equal(cid.ToString("D"), draft!.CategoryId.Value);
        using var other = Client(factory.CreateClient(), "other");
        using var isolated = await other.PostAsJsonAsync(Route, new { text = "spent 12 THB at Cafe on 2026-10-06" });
        var otherDraft = await isolated.Content.ReadFromJsonAsync<TransactionDraft>(); Assert.Null(otherDraft!.AccountId.Value); Assert.Null(otherDraft.CategoryId.Value);
        using var list = await client.GetAsync("/api/transactions"); using var json = JsonDocument.Parse(await list.Content.ReadAsStringAsync());
        Assert.Equal(1, json.RootElement.GetProperty("items").GetArrayLength());
    }

    [Fact]
    public async Task Service_failures_and_malformed_bodies_never_expose_sensitive_content_to_logs_or_errors()
    {
        var logs = new CapturedLogs();
        using var baseFactory = new TestApiFactory();
        using var factory = baseFactory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddLogging(logging => logging.AddProvider(logs));
            services.RemoveAll<ITransactionDraftInterpreter>(); services.AddSingleton<ITransactionDraftInterpreter>(new ThrowingInterpreter());
        }));
        using var client = Client(factory.CreateClient());
        foreach (var body in new[] { "{\"text\":\"spent 87.654321 THB at PrivateMerchant\"}", "{\"text\":\"PrivateMerchant 87.654321\",oops}" })
        {
            using var result = await client.PostAsync(Route, new StringContent(body, Encoding.UTF8, "application/json"));
            Assert.True(result.StatusCode is HttpStatusCode.ServiceUnavailable or HttpStatusCode.BadRequest);
            Assert.DoesNotContain("PrivateMerchant", await result.Content.ReadAsStringAsync());
            Assert.DoesNotContain("87.654321", await result.Content.ReadAsStringAsync());
        }
        var captured = string.Join(" ", logs.Values);
        Assert.DoesNotContain("PrivateMerchant", captured); Assert.DoesNotContain("87.654321", captured);
        Assert.DoesNotContain(client.DefaultRequestHeaders.Authorization!.Parameter!, captured);
    }

    [Fact]
    public async Task Request_cancellation_is_forwarded_to_the_interpreter()
    {
        var interpreter = new WaitingInterpreter(); using var baseFactory = new TestApiFactory();
        using var factory = baseFactory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ITransactionDraftInterpreter>(); services.AddSingleton<ITransactionDraftInterpreter>(interpreter);
        }));
        using var client = Client(factory.CreateClient()); using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var request = client.PostAsJsonAsync(Route, new { text = "spent 12 THB" }, cancellation.Token);
        await interpreter.Started.Task.WaitAsync(TimeSpan.FromSeconds(3)); cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
        await interpreter.Cancelled.Task.WaitAsync(TimeSpan.FromSeconds(3));
    }

    private static HttpClient Client(HttpClient client, string subject = "owner")
    {
        var token = new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(issuer: TestApiFactory.Issuer, audience: TestApiFactory.Audience,
            claims: [new Claim("sub", subject)], notBefore: DateTime.UtcNow.AddMinutes(-1), expires: DateTime.UtcNow.AddMinutes(15),
            signingCredentials: new SigningCredentials(TestApiFactory.SigningKey, SecurityAlgorithms.RsaSha256)));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token); return client;
    }
    private sealed class ThrowingInterpreter : ITransactionDraftInterpreter
    {
        public Task<TransactionDraft> InterpretAsync(UserIdentity owner, InterpretTransactionRequest request, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("PrivateMerchant 87.654321 " + request.Text);
    }
    private sealed class UnknownLengthContent : HttpContent
    {
        public UnknownLengthContent() => Headers.ContentType = new MediaTypeHeaderValue("application/json");
        protected override bool TryComputeLength(out long length) { length = 0; return false; }
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            stream.WriteAsync(Encoding.UTF8.GetBytes(new string('x', 8192))).AsTask();
    }
    private sealed class WaitingInterpreter : ITransactionDraftInterpreter
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Cancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<TransactionDraft> InterpretAsync(UserIdentity owner, InterpretTransactionRequest request, CancellationToken cancellationToken)
        {
            Started.TrySetResult();
            try { await Task.Delay(Timeout.Infinite, cancellationToken); }
            finally { Cancelled.TrySetResult(); }
            throw new InvalidOperationException();
        }
    }
    private sealed class CapturedLogs : ILoggerProvider
    {
        public ConcurrentBag<string> Values { get; } = [];
        public ILogger CreateLogger(string categoryName) => new Capture(Values);
        public void Dispose() { }
        private sealed class Capture(ConcurrentBag<string> values) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel level, EventId id, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
                values.Add(formatter(state, exception) + exception);
        }
    }
}
