using ExpenseTracker.Application.Imports;
using ExpenseTracker.Application.Identity;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Driver;
using System.Net.Http.Json;
using System.Net;
using Xunit;
namespace ExpenseTracker.IntegrationTests;

public sealed class ImportApiTests
{
    [Theory]
    [InlineData("/api/imports/uploads/")]
    [InlineData("/API/IMPORTS/UPLOADS")]
    [InlineData("/api/imports/drafts/00000000-0000-0000-0000-000000000001/PREVIEW")]
    [InlineData("/api/imports/drafts/00000000-0000-0000-0000-000000000001/preview/")]
    public async Task Accepted_parse_aliases_share_the_exact_owner_inflight_gate(string alias)
    {
        var preparation = new HeldPreparation(1);
        using var factory = new TestApiFactory().WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        { services.RemoveAll<IImportPreparationAccess>(); services.AddSingleton<IImportPreparationAccess>(preparation); }));
        using var first = Client(factory, "owner"); using var second = Client(factory, "owner");
        var held = first.PostAsJsonAsync("/api/imports/uploads", ParseBody("/api/imports/uploads"));
        try
        {
            await preparation.Entered.WaitAsync(TimeSpan.FromSeconds(5));
            using var blocked = await second.PostAsJsonAsync(alias, ParseBody(alias)).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
            Assert.NotNull(blocked.Headers.RetryAfter); Assert.Equal(1, preparation.MaximumActive);
        }
        finally { preparation.Release.TrySetResult(); using var completed = await held.WaitAsync(TimeSpan.FromSeconds(5)); }
    }
    [Fact]
    public async Task Accepted_parse_aliases_share_the_four_request_instance_capacity()
    {
        var preparation = new HeldPreparation(4);
        using var factory = new TestApiFactory().WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        { services.RemoveAll<IImportPreparationAccess>(); services.AddSingleton<IImportPreparationAccess>(preparation); }));
        var aliases = new[] { "/api/imports/uploads/", "/API/IMPORTS/UPLOADS", "/api/imports/drafts/00000000-0000-0000-0000-000000000001/PREVIEW", "/api/imports/drafts/00000000-0000-0000-0000-000000000001/preview/" };
        var clients = aliases.Select((_, i) => Client(factory, "owner" + i)).ToArray();
        var held = new List<Task<HttpResponseMessage>>();
        try
        {
            for (var i = 0; i < aliases.Length; i++)
            {
                held.Add(clients[i].PostAsJsonAsync(aliases[i], ParseBody(aliases[i])));
                await preparation.Entered.WaitAsync(TimeSpan.FromSeconds(5));
            }
            using var fifth = Client(factory, "fifth");
            using var blocked = await fifth.PostAsJsonAsync("/api/imports/uploads/", ParseBody("/api/imports/uploads/")).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
            Assert.NotNull(blocked.Headers.RetryAfter); Assert.Equal(4, preparation.MaximumActive);
        }
        finally
        {
            preparation.Release.TrySetResult();
            foreach (var pending in held) { using var completed = await pending.WaitAsync(TimeSpan.FromSeconds(5)); }
            foreach (var client in clients) client.Dispose();
        }
    }
    [Theory]
    [InlineData("/api/imports/uploads/")]
    [InlineData("/API/IMPORTS/UPLOADS/")]
    public async Task Accepted_upload_aliases_keep_the_upload_body_cap(string alias)
    {
        using var factory = new TestApiFactory(); using var client = Client(factory, "owner");
        using var response = await client.PostAsync(alias, new StringContent(new string('x', 300 * 1024), System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
    [Fact]
    public async Task Null_correction_elements_are_safe_bad_requests()
    {
        using var factory = new TestApiFactory(); using var client = Client(factory, "owner");
        using var response = await client.PatchAsJsonAsync($"/api/imports/drafts/{Guid.NewGuid()}/rows", new { version = 1, rows = new object?[] { null } });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        Assert.Equal("The import input is invalid.", problem.GetProperty("errors").GetProperty("rows")[0].GetString());
    }
    private static object ParseBody(string path) => path.Contains("preview", StringComparison.OrdinalIgnoreCase)
        ? new { version = 1, mapping = new { dateColumn = 0, dateFormat = "yyyy-MM-dd", numberConvention = "invariantDecimal", amountMode = "signedPositiveIncome", amountColumn = 1 }, incomeCategoryId = Guid.NewGuid(), expenseCategoryId = Guid.NewGuid() }
        : new { operationId = Guid.NewGuid(), sourceId = Guid.NewGuid(), accountId = Guid.NewGuid(), displayFilename = "synthetic.csv", base64 = "YQ==" };
    // Hold actual routed service calls deterministically; no parser/storage test hooks in production.
    private sealed class HeldPreparation(int heldCalls) : IImportPreparationAccess
    {
        private int calls;
        private int active;
        public int MaximumActive { get; private set; }
        public SemaphoreSlim Entered { get; } = new(0);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private async Task<ImportDraftView> Hold(CancellationToken ct)
        {
            var current = Interlocked.Increment(ref active); MaximumActive = Math.Max(MaximumActive, current);
            var call = Interlocked.Increment(ref calls); Entered.Release();
            try { if (call <= heldCalls) await Release.Task.WaitAsync(ct); return new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), ImportDraftState.Uploaded, 1, DateTimeOffset.UtcNow.AddHours(1), 1, 0, []); }
            finally { Interlocked.Decrement(ref active); }
        }
        public Task<ImportDraftView> CreateUploadAsync(UserIdentity owner, UploadStatementCommand command, CancellationToken ct) => Hold(ct);
        public Task<ImportDraftView> PreviewAsync(UserIdentity owner, Guid id, PreviewStatementCommand command, CancellationToken ct) => Hold(ct);
        public Task<ImportDraftView> GetDraftAsync(UserIdentity owner, Guid id, CancellationToken ct) => throw new NotSupportedException();
        public Task<ImportRowPage> ListRowsAsync(UserIdentity owner, Guid id, string? cursor, int limit, CancellationToken ct) => throw new NotSupportedException();
        public Task<ImportDraftView> CorrectAsync(UserIdentity owner, Guid id, CorrectImportRowsCommand command, CancellationToken ct) => throw new NotSupportedException();
        public Task CancelDraftAsync(UserIdentity owner, Guid id, long version, CancellationToken ct) => throw new NotSupportedException();
        public Task<FrozenImportDraft> FreezeAsync(UserIdentity owner, Guid id, long version, CancellationToken ct) => throw new NotSupportedException();
    }
    [Fact]
    public void Invalid_private_http_limits_fail_at_startup()
    {
        using var factory = new TestApiFactory().WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.Configure<ExpenseTracker.Api.Endpoints.ImportBoundaryLimits>(limits => limits.ParsingConcurrency = 5)));
        Assert.Throws<Microsoft.Extensions.Options.OptionsValidationException>(() => factory.CreateClient());
    }
    [Fact]
    public async Task Import_upload_is_capped_before_json_binding_and_rate_partition_is_exact()
    {
        using var factory = new TestApiFactory(); using var client = Client(factory, "owner");
        using var tooLarge = await client.PostAsync("/api/imports/uploads", new StringContent(new string('x', 3 * 1024 * 1024 + 1), System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooLarge.StatusCode);
        for (var i = 0; i < 4; i++)
        {
            using var bad = await client.PostAsync("/api/imports/uploads", new StringContent("{", System.Text.Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        }
        using var limited = await client.PostAsync("/api/imports/uploads", new StringContent("{", System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.NotNull(limited.Headers.RetryAfter);
        using var other = Client(factory, "Owner");
        using var isolated = await other.PostAsync("/api/imports/uploads", new StringContent("{", System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, isolated.StatusCode);
    }
    private static HttpClient Client(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> factory, string subject)
    {
        var client = factory.CreateClient();
        var token = new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler().WriteToken(new System.IdentityModel.Tokens.Jwt.JwtSecurityToken(
            issuer: TestApiFactory.Issuer, audience: TestApiFactory.Audience, claims: [new System.Security.Claims.Claim("sub", subject)],
            notBefore: DateTime.UtcNow.AddMinutes(-1), expires: DateTime.UtcNow.AddMinutes(15),
            signingCredentials: new Microsoft.IdentityModel.Tokens.SigningCredentials(TestApiFactory.SigningKey, Microsoft.IdentityModel.Tokens.SecurityAlgorithms.RsaSha256)));
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token); return client;
    }
    [Theory]
    [InlineData(" YQ==")]
    [InlineData("YR==")]
    [InlineData("c2VjcmV0IHJvdyB2YWx1ZQ==")]
    public async Task Invalid_uploads_fail_closed_without_echoing_content(string base64)
    {
        using var factory = new TestApiFactory(); using var client = Client(factory, "owner");
        using var response = await client.PostAsJsonAsync("/api/imports/uploads", new { operationId = Guid.NewGuid(), accountId = Guid.NewGuid(), sourceId = Guid.NewGuid(), displayFilename = "secret filename", base64 });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = await response.Content.ReadAsStringAsync(); Assert.DoesNotContain("secret", error); Assert.DoesNotContain(base64, error);
    }
    [Fact]
    public async Task Decoded_upload_and_correction_caps_are_independent_of_json_size()
    {
        using var factory = new TestApiFactory(); using var client = Client(factory, "owner");
        using var response = await client.PostAsJsonAsync("/api/imports/uploads", new { operationId = Guid.NewGuid(), accountId = Guid.NewGuid(), sourceId = Guid.NewGuid(), displayFilename = "synthetic.csv", base64 = Convert.ToBase64String(new byte[2 * 1024 * 1024 + 1]) });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var correction = await client.PatchAsync($"/api/imports/drafts/{Guid.NewGuid()}/rows", new StringContent(new string('x', 256 * 1024 + 1), System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, correction.StatusCode);
    }
    [Fact]
    public async Task Chunked_upload_is_counted_before_json_binding()
    {
        using var factory = new TestApiFactory(); using var client = Client(factory, "owner");
        using var content = new ChunkedContent();
        using var response = await client.PostAsync("/api/imports/uploads", content);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }
    private sealed class ChunkedContent : HttpContent
    {
        public ChunkedContent() { Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json"); }
        protected override bool TryComputeLength(out long length) { length = 0; return false; }
        protected override async Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context)
        {
            var chunk = new byte[1024 * 1024];
            for (var i = 0; i < 4; i++) await stream.WriteAsync(chunk);
        }
    }
    [Fact]
    public void Parsing_gate_bounds_instance_capacity_and_exact_owner_inflight()
    {
        var gate = new ExpenseTracker.Api.Endpoints.ImportRequestGate(Microsoft.Extensions.Options.Options.Create(new ExpenseTracker.Api.Endpoints.ImportBoundaryLimits()));
        var owner = new ExpenseTracker.Application.Identity.UserIdentity("issuer", "owner");
        Assert.True(gate.TryEnter(owner)); Assert.False(gate.TryEnter(owner));
        var others = Enumerable.Range(0, 3).Select(i => new ExpenseTracker.Application.Identity.UserIdentity("issuer", "owner" + i)).ToArray();
        foreach (var other in others) Assert.True(gate.TryEnter(other));
        Assert.False(gate.TryEnter(owner with { Subject = "Owner" }));
        gate.Exit(owner); Assert.True(gate.TryEnter(owner with { Subject = "Owner" }));
        gate.Exit(owner with { Subject = "Owner" }); foreach (var other in others) gate.Exit(other);
        Assert.True(gate.TryEnter(owner)); gate.Exit(owner);
    }
    [Fact]
    public void Corrected_decimal_transport_never_rounds_excess_precision()
    {
        var financial = new ExpenseTracker.Api.Contracts.ImportFinancialContract(new DateOnly(2026, 10, 1), "expense", "1.00000000000000000000000000001", "THB", null);
        Assert.Throws<ExpenseTracker.Domain.Common.DomainValidationException>(() => financial.ToFinancial());
    }
    [LiveLedgerFact]
    public async Task Owned_workflow_preserves_headers_decimal_strings_versions_and_single_confirmation()
    {
        var connection = Environment.GetEnvironmentVariable("LEDGER_MONGO_CONNECTION_STRING")!;
        var database = "import_api_" + Guid.NewGuid().ToString("N");
        var mongo = new MongoDB.Driver.MongoClient(connection);
        try
        {
            using var factory = new TestApiFactory(configuration: new Dictionary<string, string?> { ["MongoDb:ConnectionString"] = connection, ["MongoDb:DatabaseName"] = database }, liveLedger: true);
            using var client = Client(factory, "owner"); using var foreign = Client(factory, "Owner");
            var account = await Send(client, "/api/accounts", new { name = "Synthetic", type = "bank", currency = "THB", openingBalance = "0" });
            var accountId = account.GetProperty("id").GetGuid();
            var income = await Send(client, "/api/categories", new { name = "Synthetic income", transactionType = "income", icon = "tag", colorToken = "blue" });
            var expense = await Send(client, "/api/categories", new { name = "Synthetic expense", transactionType = "expense", icon = "tag", colorToken = "blue" });
            var sourceId = Guid.NewGuid();
            await Send(client, "/api/imports/sources", new { id = sourceId, accountId, label = "Synthetic source" });
            var mapping = new { dateColumn = 0, dateFormat = "yyyy-MM-dd", numberConvention = "invariantDecimal", amountMode = "signedPositiveIncome", amountColumn = 1 };
            var profileId = Guid.NewGuid();
            await Send(client, $"/api/imports/sources/{sourceId}/profiles", new { id = profileId, sourceId, label = "Synthetic mapping", mapping });
            using var editedProfile = await client.PatchAsJsonAsync($"/api/imports/profiles/{profileId}", new { id = profileId, sourceId, label = "Synthetic edited mapping", mapping, version = 1 }); Assert.Equal(HttpStatusCode.OK, editedProfile.StatusCode);
            var profiles = await client.GetFromJsonAsync<System.Text.Json.JsonElement>($"/api/imports/sources/{sourceId}/profiles"); Assert.Equal(1, profiles.GetArrayLength());
            using var foreignProfiles = await foreign.GetAsync($"/api/imports/sources/{sourceId}/profiles"); Assert.Equal(HttpStatusCode.NotFound, foreignProfiles.StatusCode);
            var uploaded = await Send(client, "/api/imports/uploads", new { operationId = Guid.NewGuid(), sourceId, accountId, displayFilename = "synthetic.csv", base64 = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("Date,Amount\n2026-10-01,-12.3400\n2026-10-02,-8\n")) });
            var draft = uploaded.GetProperty("id").GetGuid();
            Assert.Equal("Date", uploaded.GetProperty("columns")[0].GetProperty("header").GetString());
            using var denied = await foreign.GetAsync($"/api/imports/drafts/{draft}"); Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
            var preview = await Send(client, $"/api/imports/drafts/{draft}/preview", new { version = 1, mapping, profileId, profileVersion = 2, incomeCategoryId = income.GetProperty("id").GetGuid(), expenseCategoryId = expense.GetProperty("id").GetGuid() });
            using var deleteProfile = await client.DeleteAsync($"/api/imports/profiles/{profileId}?sourceId={sourceId}&version=2"); Assert.Equal(HttpStatusCode.NoContent, deleteProfile.StatusCode);
            Assert.Equal(2, preview.GetProperty("version").GetInt64());
            var rows = await client.GetFromJsonAsync<System.Text.Json.JsonElement>($"/api/imports/drafts/{draft}/rows?limit=1");
            Assert.Equal("-12.3400", rows.GetProperty("rows")[0].GetProperty("original").GetProperty("amount").GetString());
            Assert.Equal("12.34", rows.GetProperty("rows")[0].GetProperty("proposal").GetProperty("amount").GetString());
            Assert.Equal(expense.GetProperty("id").GetGuid(), rows.GetProperty("rows")[0].GetProperty("categoryId").GetGuid());
            var cursor = rows.GetProperty("continuation").GetString();
            using var stale = await client.PatchAsJsonAsync($"/api/imports/drafts/{draft}/rows", new { version = 1, rows = new[] { new { rowNumber = 1, excluded = true } } }); Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
            var transactions = await client.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/transactions"); Assert.Equal(0, transactions.GetProperty("items").GetArrayLength());
            using var corrected = await client.PatchAsJsonAsync($"/api/imports/drafts/{draft}/rows", new { version = 2, rows = new[] { new { rowNumber = 1, note = "Synthetic corrected note", financial = new { occurredOn = "2026-10-01", transactionType = "expense", amount = "13.123456789012345678901234567", currency = "THB", merchant = (string?)null } } } });
            Assert.Equal(HttpStatusCode.OK, corrected.StatusCode);
            var current = await client.GetFromJsonAsync<System.Text.Json.JsonElement>($"/api/imports/drafts/{draft}/rows?limit=1");
            Assert.Equal("Synthetic corrected note", current.GetProperty("rows")[0].GetProperty("note").GetString());
            Assert.Equal("13.123456789012345678901234567", current.GetProperty("rows")[0].GetProperty("proposal").GetProperty("amount").GetString());
            Assert.Equal("-12.3400", current.GetProperty("rows")[0].GetProperty("original").GetProperty("amount").GetString());
            var operationId = Guid.NewGuid();
            var job = await Send(client, $"/api/imports/drafts/{draft}/confirm", new { operationId, version = 3 });
            var replay = await Send(client, $"/api/imports/drafts/{draft}/confirm", new { operationId, version = 3 });
            Assert.Equal(job.GetProperty("id").GetGuid(), replay.GetProperty("id").GetGuid());
            Assert.Equal(2, job.GetProperty("total").GetInt32()); Assert.Equal(2, job.GetProperty("pending").GetInt32());
            Assert.Equal("pending", job.GetProperty("state").GetString());
            using var duplicate = await client.PostAsJsonAsync($"/api/imports/drafts/{draft}/confirm", new { operationId = Guid.NewGuid(), version = 3 }); Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
            using var cursorChanged = await client.GetAsync($"/api/imports/drafts/{draft}/rows?cursor={Uri.EscapeDataString(cursor!)}"); Assert.Equal(HttpStatusCode.Conflict, cursorChanged.StatusCode);
            using var foreignJob = await foreign.GetAsync($"/api/imports/jobs/{job.GetProperty("id").GetGuid()}"); Assert.Equal(HttpStatusCode.NotFound, foreignJob.StatusCode);
            var expiredUpload = await Send(client, "/api/imports/uploads", new { operationId = Guid.NewGuid(), sourceId, accountId, displayFilename = "synthetic.csv", base64 = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("Date,Amount\n2026-10-01,-1\n")) });
            var canceledId = expiredUpload.GetProperty("id").GetGuid();
            using var canceled = await client.DeleteAsync($"/api/imports/drafts/{canceledId}?version=1"); Assert.Equal(HttpStatusCode.NoContent, canceled.StatusCode);
            using var expired = await client.GetAsync($"/api/imports/drafts/{canceledId}"); Assert.Equal(HttpStatusCode.Gone, expired.StatusCode);
            var root = await mongo.GetDatabase(database).GetCollection<MongoDB.Bson.BsonDocument>("importDrafts").Find(new MongoDB.Bson.BsonDocument("_id", draft.ToString("D"))).FirstOrDefaultAsync();
            Assert.DoesNotContain("\"Header\"", root["payload"].AsString);
            using var cancelConfirmed = await client.DeleteAsync($"/api/imports/drafts/{draft}?version=4"); Assert.Equal(HttpStatusCode.Conflict, cancelConfirmed.StatusCode);
        }
        finally { await mongo.DropDatabaseAsync(database); }
    }
    private static async Task<System.Text.Json.JsonElement> Send(HttpClient client, string path, object body)
    {
        using var response = await client.PostAsJsonAsync(path, body);
        Assert.True(response.IsSuccessStatusCode, $"Expected success, got {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
    }
    [Theory]
    [InlineData("/api/imports/sources?accountId=00000000-0000-0000-0000-000000000001")]
    [InlineData("/api/imports/drafts/00000000-0000-0000-0000-000000000001")]
    [InlineData("/api/imports/jobs/00000000-0000-0000-0000-000000000001")]
    public async Task Import_reads_require_authentication(string path)
    {
        using var factory = new TestApiFactory(); using var client = factory.CreateClient();
        using var response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
