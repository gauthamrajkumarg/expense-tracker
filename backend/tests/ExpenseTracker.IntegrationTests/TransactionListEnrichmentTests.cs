using System.Collections.Concurrent;
using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Json;
using System.Threading.Channels;
using ExpenseTracker.Application.Accounts;
using ExpenseTracker.Application.Categories;
using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Transactions;
using ExpenseTracker.Domain.Accounts;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Money;
using ExpenseTracker.Domain.Transactions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace ExpenseTracker.IntegrationTests;

public sealed class TransactionListEnrichmentTests
{
    [Fact]
    public async Task Full_page_overlaps_bounded_reads_preserving_order_cursor_and_per_row_fallbacks()
    {
        using var f = new Fixture();
        var rows = await f.Seed("owner", 101);
        f.Access.Failed = rows[0].Id;
        f.Access.OldVersion = rows[1].Id;
        using var client = f.Client("owner");
        using var cancellation = new CancellationTokenSource();
        var request = client.GetAsync("/api/transactions?limit=100", cancellation.Token);
        try
        {
            // No wall-clock latency assertion: eight calls must be in flight before
            // any dependency is released; later completions deliberately run out of order.
            await f.Access.CompleteWaves("owner", 100);
            using var response = await request.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var items = json.RootElement.GetProperty("items").EnumerateArray().ToArray();
            Assert.Equal(rows.Take(100).Select(row => row.Id), items.Select(item => item.GetProperty("id").GetGuid()));
            Assert.Equal(rows[0].Amount.Value.ToString(CultureInfo.InvariantCulture), items[0].GetProperty("amount").GetString());
            Assert.Equal(JsonValueKind.Null, items[0].GetProperty("normalization").ValueKind);
            Assert.Equal(JsonValueKind.Null, items[1].GetProperty("normalization").ValueKind);
            Assert.All(items.Skip(2), item => Assert.Equal(item.GetProperty("amount").GetString(),
                item.GetProperty("normalization").GetProperty("normalizedAmount").GetString()));
            var cursor = TransactionCursor.Decode(json.RootElement.GetProperty("nextCursor").GetString()!);
            Assert.Equal(rows[99].Id, cursor.Id); Assert.Equal(rows[99].OccurredOn, cursor.OccurredOn);
            Assert.Equal(8, f.Access.Peak("owner"));
            Assert.Equal(100, f.Access.Started("owner"));
        }
        finally { cancellation.Cancel(); }
    }

    [Fact]
    public async Task Canceling_a_page_cancels_in_flight_reads_without_starting_the_rest()
    {
        using var f = new Fixture(); await f.Seed("owner", 100);
        using var client = f.Client("owner"); using var cancellation = new CancellationTokenSource();
        var request = client.GetAsync("/api/transactions?limit=100", cancellation.Token);
        try
        {
            var batch = await f.Access.Take("owner", 8);
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
            await Task.WhenAll(batch.Select(call => call.Finished.Task)).WaitAsync(TimeSpan.FromSeconds(10));
            Assert.All(batch, call => Assert.True(call.Canceled));
            Assert.Equal(8, f.Access.Started("owner"));
            Assert.Equal(0, f.Access.Active("owner"));
        }
        finally { cancellation.Cancel(); }
    }

    [Fact]
    public async Task Concurrent_owner_pages_keep_their_own_rows_and_normalization_lookups()
    {
        using var f = new Fixture();
        var first = await f.Seed("owner", 16); var second = await f.Seed("OWNER", 16);
        using var a = f.Client("owner"); using var b = f.Client("OWNER");
        using var cancellation = new CancellationTokenSource();
        var firstRequest = a.GetAsync("/api/transactions?limit=100", cancellation.Token);
        var secondRequest = b.GetAsync("/api/transactions?limit=100", cancellation.Token);
        try
        {
            await Task.WhenAll(f.Access.CompleteWaves("owner", 16), f.Access.CompleteWaves("OWNER", 16));
            foreach (var (request, expected) in new[] { (firstRequest, first), (secondRequest, second) })
            {
                using var response = await request.WaitAsync(TimeSpan.FromSeconds(10));
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                var items = json.RootElement.GetProperty("items").EnumerateArray().ToArray();
                Assert.Equal(expected.Select(row => row.Id), items.Select(item => item.GetProperty("id").GetGuid()));
                Assert.All(items, item => Assert.Equal("same_currency", item.GetProperty("normalization").GetProperty("status").GetString()));
                Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("nextCursor").ValueKind);
            }
            Assert.Equal(8, f.Access.Peak("owner")); Assert.Equal(8, f.Access.Peak("OWNER"));
            Assert.Empty(f.Access.OwnerMismatches);
        }
        finally { cancellation.Cancel(); }
    }

    private sealed class Fixture : IDisposable
    {
        private readonly TestApiFactory original = new();
        private readonly WebApplicationFactory<Program> factory;
        public ControlledAccess Access { get; } = new();
        public Fixture() => factory = original.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ITransactionNormalizationAccess>();
            services.AddSingleton<ITransactionNormalizationAccess>(Access);
        }));
        public HttpClient Client(string subject)
        {
            var client = factory.CreateClient();
            var token = new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(issuer: TestApiFactory.Issuer,
                audience: TestApiFactory.Audience, claims: [new Claim("sub", subject)], notBefore: DateTime.UtcNow.AddMinutes(-1),
                expires: DateTime.UtcNow.AddMinutes(15), signingCredentials: new SigningCredentials(TestApiFactory.SigningKey, SecurityAlgorithms.RsaSha256)));
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return client;
        }
        public async Task<FinancialTransaction[]> Seed(string subject, int count)
        {
            using var scope = factory.Services.CreateScope();
            var owner = new UserIdentity(TestApiFactory.Issuer, subject); var now = DateTimeOffset.UtcNow;
            var account = FinancialAccount.Create(OwnerKey.Create(owner.Issuer, owner.Subject), "Synthetic", "cash", CurrencyCode.Create("USD"), MoneyAmount.Create(0), now);
            await scope.ServiceProvider.GetRequiredService<IFinancialAccountRepository>().CreateAsync(owner, account, default);
            var category = (await scope.ServiceProvider.GetRequiredService<ICategoryRepository>().ListAsync(owner, "expense", false, default))[0];
            var repository = scope.ServiceProvider.GetRequiredService<ITransactionRepository>();
            var rows = new FinancialTransaction[count];
            for (var i = 0; i < count; i++)
            {
                rows[i] = FinancialTransaction.Create(account.OwnerKey, account, category, "expense", MoneyAmount.Create(i + 1), new DateOnly(2026, 10, 16).AddDays(-i), null, now);
                await repository.CreateAsync(owner, rows[i], default);
                Access.Rows[rows[i].Id] = rows[i];
            }
            return rows;
        }
        public void Dispose() { factory.Dispose(); original.Dispose(); }
    }

    private sealed class ControlledAccess : ITransactionNormalizationAccess
    {
        public ConcurrentDictionary<Guid, FinancialTransaction> Rows { get; } = new();
        public ConcurrentBag<Guid> OwnerMismatches { get; } = [];
        public Guid Failed, OldVersion;
        private readonly ConcurrentDictionary<string, State> states = new();
        private State For(string subject) => states.GetOrAdd(subject, _ => new());
        public int Peak(string subject) => For(subject).Peak;
        public int Started(string subject) => For(subject).Started;
        public int Active(string subject) => For(subject).Active;
        public async Task<Pending[]> Take(string subject, int count)
        {
            var batch = new Pending[count];
            for (var i = 0; i < count; i++)
                batch[i] = await For(subject).Calls.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
            return batch;
        }
        public async Task CompleteWaves(string subject, int count)
        {
            for (var offset = 0; offset < count; offset += 8)
            {
                var batch = await Take(subject, Math.Min(8, count - offset));
                foreach (var call in batch.Reverse())
                {
                    call.Release.TrySetResult();
                    await call.Finished.Task.WaitAsync(TimeSpan.FromSeconds(10));
                }
            }
        }
        public async Task<TransactionNormalizationView?> GetCurrentAsync(UserIdentity owner, Guid transactionId, CancellationToken cancellationToken)
        {
            var state = For(owner.Subject); var call = new Pending();
            lock (state) { state.Started++; state.Active++; state.Peak = Math.Max(state.Peak, state.Active); }
            state.Calls.Writer.TryWrite(call);
            try
            {
                await call.Release.Task.WaitAsync(cancellationToken);
                var row = Rows[transactionId];
                if (row.OwnerKey != OwnerKey.Create(owner.Issuer, owner.Subject))
                { OwnerMismatches.Add(transactionId); throw new InvalidOperationException("Wrong normalization owner"); }
                if (transactionId == Failed) throw new InvalidOperationException("Synthetic read failure");
                var amount = row.Amount.Value.ToString(CultureInfo.InvariantCulture);
                return new(new(Guid.NewGuid(), row.OwnerKey, Guid.NewGuid(), row.Id, transactionId == OldVersion ? 0 : row.Version,
                    amount, "USD", amount, "USD", "1", "same-currency", "v1", row.OccurredOn, null, row.CreatedAt, row.CreatedAt,
                    "midpoint-to-even", 2, "same_currency", null, null), false);
            }
            catch (OperationCanceledException) { call.Canceled = true; throw; }
            finally { lock (state) state.Active--; call.Finished.TrySetResult(); }
        }
        public Task<TransactionNormalizationSnapshot> NormalizeAsync(UserIdentity owner, Guid transactionId, Guid operationId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<TransactionNormalizationSnapshot?> NormalizeVersionAsync(UserIdentity owner, Guid transactionId, long expectedVersion, Guid operationId, CancellationToken cancellationToken) => throw new NotSupportedException();
        private sealed class State
        {
            public int Active, Peak, Started;
            public Channel<Pending> Calls { get; } = Channel.CreateUnbounded<Pending>();
        }
    }
    private sealed class Pending
    {
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Finished { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Canceled;
    }
}
