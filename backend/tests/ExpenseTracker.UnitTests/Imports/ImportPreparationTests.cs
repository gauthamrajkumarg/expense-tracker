using ExpenseTracker.Application.Categories;
using System.Collections.Immutable;
using System.Text;
using ExpenseTracker.Application.Imports;
using ExpenseTracker.Application.Ledger;
using ExpenseTracker.Application.Identity;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Imports;
using ExpenseTracker.Domain.Accounts;
using ExpenseTracker.Domain.Categories;
using ExpenseTracker.Domain.Money;
using ExpenseTracker.Domain.Transactions;
using ExpenseTracker.Testing;
using Xunit;

namespace ExpenseTracker.UnitTests.Imports;

public sealed class ImportPreparationTests
{
    private static readonly UserIdentity Owner = new("issuer", "subject");
    [Fact]
    public async Task Upload_replay_pins_bytes_and_source_and_never_creates_ledger_entries()
    {
        var f = await Fixture.Create(); var command = f.Upload();
        var draft = await f.Service.CreateUploadAsync(Owner, command, default);
        Assert.Equal(draft, await f.Service.CreateUploadAsync(Owner, command, default));
        await Assert.ThrowsAsync<LedgerConflictException>(() => f.Service.CreateUploadAsync(Owner, command with { DisplayFilename = "changed.csv" }, default));
        Assert.Equal(ImportDraftState.Uploaded, draft.State);
        Assert.Equal(1, draft.RowCount);
        Assert.Empty(f.Store.Rows);
    }
    [Fact]
    public async Task Three_draft_quota_is_released_by_atomic_cancellation_and_tombstone_replays()
    {
        var f = await Fixture.Create(); var firstCommand = f.Upload();
        var first = await f.Service.CreateUploadAsync(Owner, firstCommand, default);
        await f.Service.CreateUploadAsync(Owner, f.Upload(), default);
        await f.Service.CreateUploadAsync(Owner, f.Upload(), default);
        await Assert.ThrowsAsync<LedgerConflictException>(() => f.Service.CreateUploadAsync(Owner, f.Upload(), default));
        await f.Service.CancelDraftAsync(Owner, first.Id, 1, default);
        Assert.False(f.Store.Uploads.ContainsKey(first.Id));
        Assert.Equal(ImportDraftState.Expired, (await f.Service.CreateUploadAsync(Owner, firstCommand, default)).State);
        await f.Service.CreateUploadAsync(Owner, f.Upload(), default);
    }
    [Theory]
    [InlineData("YQ==\n")]
    [InlineData("!!!!")]
    [InlineData("bm90LWNzdg==")]
    public async Task Malformed_upload_never_persists_raw_payload(string encoded)
    {
        var f = await Fixture.Create();
        await Assert.ThrowsAsync<DomainValidationException>(() => f.Service.CreateUploadAsync(Owner, f.Upload() with { Base64 = encoded }, default));
        Assert.Empty(f.Store.Drafts); Assert.Empty(f.Store.Uploads);
    }
    [Fact]
    public async Task Correction_replaces_invalid_financial_proposal_and_stale_version_cannot_overwrite_it()
    {
        var f = await Fixture.Create(); var draft = await f.Service.CreateUploadAsync(Owner, f.Upload("date,amount\nwrong,-12\n"), default);
        var preview = await f.Service.PreviewAsync(Owner, draft.Id, f.Mapping(1), default);
        Assert.Equal(1, preview.IssueCount);
        var corrected = await f.Service.CorrectAsync(Owner, draft.Id, new(2, [new(1, new(new(2026, 10, 1), "expense", 12m, "THB", "Shop"))]), default);
        Assert.Equal(3, corrected.Version); Assert.Equal(0, corrected.IssueCount);
        await Assert.ThrowsAsync<LedgerConflictException>(() => f.Service.CorrectAsync(Owner, draft.Id, new(2, [new(1, Excluded: true)]), default));
        var frozen = await f.Service.FreezeAsync(Owner, draft.Id, 3, default);
        var row = Assert.Single(frozen.Rows);
        Assert.True(row.CorrectionApplied); Assert.NotEqual(Guid.Empty, row.OperationId);
        Assert.Equal("12", row.Command.Amount); Assert.Equal("wrong", row.Original.Date);
        Assert.Equal(TransactionAssignmentSource.Import, row.Command.AssignmentSource);
        Assert.False(f.Store.Uploads.ContainsKey(draft.Id));
    }
    [Fact]
    public async Task Only_an_uncorrected_system_fallback_is_marked_uncategorized()
    {
        var f = await Fixture.Create();
        var otherIncome = SystemCategories.All.Single(x => x.Name == "Other income");
        var otherExpense = SystemCategories.All.Single(x => x.Name == "Other expense");
        var draft = await f.Service.CreateUploadAsync(Owner, f.Upload(), default);
        var mapping = f.Mapping(1) with { IncomeCategoryId = otherIncome.Id, ExpenseCategoryId = otherExpense.Id };
        await f.Service.PreviewAsync(Owner, draft.Id, mapping, default);

        var fallback = Assert.Single((await f.Service.FreezeAsync(Owner, draft.Id, 2, default)).Rows);

        Assert.Equal(TransactionAssignmentSource.Uncategorized, fallback.Command.AssignmentSource);

        var selected = Category.Create(OwnerKey.Create(Owner.Issuer, Owner.Subject), "Travel", "expense", f.Clock.Now);
        await f.Categories.CreateAsync(Owner, selected, default);
        var mappedDraft = await f.Service.CreateUploadAsync(Owner,
            f.Upload("date,amount,category\n2026-10-01,-12,Travel\n"), default);
        var mapped = f.Mapping(1) with
        {
            Mapping = f.Mapping(1).Mapping with { CategoryColumn = 2 },
            IncomeCategoryId = otherIncome.Id,
            ExpenseCategoryId = otherExpense.Id
        };
        await f.Service.PreviewAsync(Owner, mappedDraft.Id, mapped, default);
        var resolved = Assert.Single((await f.Service.FreezeAsync(Owner, mappedDraft.Id, 2, default)).Rows);
        Assert.Equal(TransactionAssignmentSource.Import, resolved.Command.AssignmentSource);
    }
    [Fact]
    public async Task Expired_drafts_and_exact_case_foreign_owners_cannot_read_payload()
    {
        var f = await Fixture.Create(); var draft = await f.Service.CreateUploadAsync(Owner, f.Upload(), default);
        await Assert.ThrowsAsync<LedgerNotFoundException>(() => f.Service.GetDraftAsync(new("Issuer", "subject"), draft.Id, default));
        f.Clock.Now += TimeSpan.FromHours(24);
        await Assert.ThrowsAsync<ImportDraftExpiredException>(() => f.Service.ListRowsAsync(Owner, draft.Id, null, 50, default));
        Assert.False(f.Store.Uploads.ContainsKey(draft.Id));
    }
    [Fact]
    public async Task Unreviewed_possible_duplicate_blocks_freeze_and_keep_is_bound_to_reviewed_candidates()
    {
        var f = await Fixture.Create(); f.Store.Candidates = new(7, [Guid.NewGuid()]);
        var draft = await f.Service.CreateUploadAsync(Owner, f.Upload(), default);
        await f.Service.PreviewAsync(Owner, draft.Id, f.Mapping(1), default);
        await Assert.ThrowsAsync<DomainValidationException>(() => f.Service.FreezeAsync(Owner, draft.Id, 2, default));
        await f.Service.CorrectAsync(Owner, draft.Id, new(2, [new(1, DuplicateDecision: ImportDuplicateDecision.Keep)]), default);
        var frozen = await f.Service.FreezeAsync(Owner, draft.Id, 3, default);
        Assert.Equal(7, Assert.Single(frozen.Rows).CandidateBaseline.FingerprintRevision);
    }

    [Fact]
    public async Task Expired_upload_operation_replay_returns_expired_metadata_and_purges_raw_payload()
    {
        var f = await Fixture.Create(); var command = f.Upload();
        await f.Service.CreateUploadAsync(Owner, command, default); f.Clock.Now += TimeSpan.FromHours(24);
        var replay = await f.Service.CreateUploadAsync(Owner, command, default);
        Assert.Equal(ImportDraftState.Expired, replay.State); Assert.Empty(f.Store.Uploads);
    }
    [Fact]
    public async Task Row_cursor_is_bound_to_draft_version_and_confirmation_rechecks_archived_references()
    {
        var f = await Fixture.Create();
        var draft = await f.Service.CreateUploadAsync(Owner, f.Upload("date,amount\n2026-10-01,-12\n2026-10-02,-13\n"), default);
        await f.Service.PreviewAsync(Owner, draft.Id, f.Mapping(1), default);
        var first = await f.Service.ListRowsAsync(Owner, draft.Id, null, 1, default);
        Assert.Equal(1, Assert.Single(first.Rows).RowNumber); Assert.NotNull(first.Continuation);
        Assert.Equal(2, Assert.Single((await f.Service.ListRowsAsync(Owner, draft.Id, first.Continuation, 1, default)).Rows).RowNumber);
        await f.Service.CorrectAsync(Owner, draft.Id, new(2, [new(1, Excluded: true)]), default);
        await Assert.ThrowsAsync<LedgerConflictException>(() => f.Service.ListRowsAsync(Owner, draft.Id, first.Continuation, 1, default));
        await Assert.ThrowsAsync<DomainValidationException>(() => f.Service.ListRowsAsync(Owner, draft.Id, null, 101, default));
    }
    [Theory]
    [InlineData(200, 1000, false)]
    [InlineData(201, 1000, true)]
    [InlineData(200, 1001, true)]
    public async Task Merchant_and_note_length_limits_remain_visible_in_preview(int merchantLength, int noteLength, bool invalid)
    {
        var f = await Fixture.Create(); var csv = "date,amount,merchant,note\n2026-10-01,-12," + new string('m', merchantLength) + "," + new string('n', noteLength) + "\n";
        var draft = await f.Service.CreateUploadAsync(Owner, f.Upload(csv), default);
        var mapping = f.Mapping(1) with { Mapping = f.Mapping(1).Mapping with { MerchantColumn = 2, NoteColumn = 3 } };
        var preview = await f.Service.PreviewAsync(Owner, draft.Id, mapping, default);
        Assert.Equal(invalid ? 1 : 0, preview.IssueCount);
        if (invalid) await Assert.ThrowsAsync<DomainValidationException>(() => f.Service.FreezeAsync(Owner, draft.Id, 2, default));
        else Assert.Single((await f.Service.FreezeAsync(Owner, draft.Id, 2, default)).Rows);
    }
    [Fact]
    public async Task Excluding_a_row_does_not_require_repairing_its_invalid_note()
    {
        var f = await Fixture.Create();
        var draft = await f.Service.CreateUploadAsync(Owner, f.Upload("date,amount,note\n2026-10-01,-12," + new string('n', 1001) + "\n2026-10-02,-13,valid\n"), default);
        var mapping = f.Mapping(1) with { Mapping = f.Mapping(1).Mapping with { NoteColumn = 2 } };
        await f.Service.PreviewAsync(Owner, draft.Id, mapping, default);

        var corrected = await f.Service.CorrectAsync(Owner, draft.Id, new(2, [new(1, Excluded: true)]), default);
        var frozen = await f.Service.FreezeAsync(Owner, draft.Id, corrected.Version, default);

        Assert.Equal(2, frozen.Rows.Length);
        Assert.True(frozen.Rows[0].Excluded);
        Assert.False(frozen.Rows[1].Excluded);
    }
    [Fact]
    public async Task Unknown_category_requires_explicit_default_acknowledgement_and_preserves_original()
    {
        var f = await Fixture.Create(); var draft = await f.Service.CreateUploadAsync(Owner, f.Upload("date,amount,category\n2026-10-01,-12,Unknown\n"), default);
        var mapping = f.Mapping(1) with { Mapping = f.Mapping(1).Mapping with { CategoryColumn = 2 } };
        Assert.Equal(1, (await f.Service.PreviewAsync(Owner, draft.Id, mapping, default)).IssueCount);
        var row = Assert.Single((await f.Service.ListRowsAsync(Owner, draft.Id, null, 50, default)).Rows);
        Assert.Equal("category_unresolved", Assert.Single(row.Issues).Code);
        Assert.Equal(0, (await f.Service.PreviewAsync(Owner, draft.Id, mapping with { ExpectedVersion = 2, AcknowledgeDefaultCategory = true }, default)).IssueCount);
        Assert.Equal("Unknown", Assert.Single((await f.Service.FreezeAsync(Owner, draft.Id, 3, default)).Rows).Original.Category);
    }
    [Fact]
    public async Task Correcting_financial_content_keeps_original_identity_but_rechecks_currency_and_merchant_controls()
    {
        var f = await Fixture.Create(); var draft = await f.Service.CreateUploadAsync(Owner, f.Upload(), default);
        await f.Service.PreviewAsync(Owner, draft.Id, f.Mapping(1), default);
        foreach (var financial in new[] { new ImportFinancialData(new(2026, 10, 1), "expense", 12, "USD", "Shop"), new ImportFinancialData(new(2026, 10, 1), "expense", 12, "THB", "bad\tmerchant") })
            await Assert.ThrowsAsync<DomainValidationException>(() => f.Service.CorrectAsync(Owner, draft.Id, new(2, [new(1, financial)]), default));
        Assert.Equal(2, (await f.Service.GetDraftAsync(Owner, draft.Id, default)).Version);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Certain_source_identity_match_bypasses_possible_duplicate_decision_and_conflict_requires_resolution(bool changed)
    {
        var f = await Fixture.Create();
        f.Store.Candidates = new(1, [Guid.NewGuid()]);
        f.Store.HardMatch = new(ImportIdentityV1.FinancialFingerprint(new(new(2026, 10, 1), "expense", changed ? 13 : 12, "THB", null)), Guid.NewGuid());
        var draft = await f.Service.CreateUploadAsync(Owner, f.Upload(), default);
        await f.Service.PreviewAsync(Owner, draft.Id, f.Mapping(1), default);
        var row = Assert.Single((await f.Service.ListRowsAsync(Owner, draft.Id, null, 50, default)).Rows);
        Assert.Equal(changed ? "source_identity_conflict" : "source_duplicate", row.IdentityReview?.Code);
        if (changed) await Assert.ThrowsAsync<DomainValidationException>(() => f.Service.FreezeAsync(Owner, draft.Id, 2, default));
        else Assert.Single((await f.Service.FreezeAsync(Owner, draft.Id, 2, default)).Rows);
    }
    [Theory]
    [InlineData("2026-10-01", false)]
    [InlineData("invalid-date", true)]
    public async Task Note_only_correction_regenerates_financial_proposal_and_preserves_remaining_financial_errors(string date, bool invalidFinancial)
    {
        var f = await Fixture.Create(); var originalNote = new string('n', 1001);
        var draft = await f.Service.CreateUploadAsync(Owner, f.Upload($"date,amount,note\n{date},-12,{originalNote}\n"), default);
        var mapping = f.Mapping(1) with { Mapping = f.Mapping(1).Mapping with { NoteColumn = 2 } };
        await f.Service.PreviewAsync(Owner, draft.Id, mapping, default);
        var original = Assert.Single((await f.Service.ListRowsAsync(Owner, draft.Id, null, 50, default)).Rows);
        Assert.Null(original.Proposal);
        var sourceKey = Assert.Single(f.Store.Rows[draft.Id]).SourceIdentityKey;
        var corrected = await f.Service.CorrectAsync(Owner, draft.Id, new(2, [new(1, Note: "fixed")]), default);
        var row = Assert.Single((await f.Service.ListRowsAsync(Owner, draft.Id, null, 50, default)).Rows);
        Assert.Equal(original.Original, row.Original); Assert.Equal(sourceKey, Assert.Single(f.Store.Rows[draft.Id]).SourceIdentityKey);
        Assert.True(row.CorrectionApplied); Assert.DoesNotContain(row.Issues, issue => issue.Code == "note_invalid");
        if (invalidFinancial)
        {
            Assert.Equal(1, corrected.IssueCount); Assert.Null(row.Proposal);
            Assert.Equal("date_invalid", Assert.Single(row.Issues).Code);
            await Assert.ThrowsAsync<DomainValidationException>(() => f.Service.FreezeAsync(Owner, draft.Id, 3, default));
        }
        else
        {
            Assert.Equal(0, corrected.IssueCount); Assert.NotNull(row.Proposal); Assert.Equal(12m, row.Proposal.Amount);
            var frozen = Assert.Single((await f.Service.FreezeAsync(Owner, draft.Id, 3, default)).Rows);
            Assert.Equal("fixed", frozen.Command.Note); Assert.Equal(originalNote, frozen.Original.Note);
            Assert.Equal(new DateOnly(2026, 10, 1), frozen.Command.OccurredOn); Assert.Equal("12", frozen.Command.Amount);
        }
    }
    [Theory]
    [InlineData(null, false, false, false)]
    [InlineData("Income", false, false, false)]
    [InlineData("Unknown", false, false, true)]
    [InlineData("Unknown", true, false, false)]
    [InlineData("Unknown", false, true, false)]
    public async Task Note_only_income_repair_resolves_categories_for_regenerated_direction_and_requires_unknown_category_acknowledgement(
        string? sourceCategory, bool acknowledgeDefault, bool explicitCategory, bool unresolved)
    {
        var f = await Fixture.Create(); var originalNote = new string('n', 1001);
        var selected = Category.Create(OwnerKey.Create(Owner.Issuer, Owner.Subject), "Selected income", "income", f.Clock.Now);
        await f.Categories.CreateAsync(Owner, selected, default);
        var csv = $"date,amount,note,category\n2026-10-01,12,{originalNote},{sourceCategory}\n";
        var draft = await f.Service.CreateUploadAsync(Owner, f.Upload(csv), default);
        var mapping = f.Mapping(1) with { Mapping = f.Mapping(1).Mapping with { NoteColumn = 2, CategoryColumn = sourceCategory is null ? null : 3 }, AcknowledgeDefaultCategory = acknowledgeDefault };
        await f.Service.PreviewAsync(Owner, draft.Id, mapping, default);
        var original = Assert.Single(f.Store.Rows[draft.Id]);
        await f.Service.CorrectAsync(Owner, draft.Id, new(2, [new(1, CategoryId: explicitCategory ? selected.Id : null, Note: "fixed")]), default);
        var row = Assert.Single((await f.Service.ListRowsAsync(Owner, draft.Id, null, 50, default)).Rows);
        Assert.Equal(original.Preview.Original, row.Original); Assert.Equal(original.SourceIdentityKey, Assert.Single(f.Store.Rows[draft.Id]).SourceIdentityKey);
        Assert.Equal("income", row.Proposal!.TransactionType); Assert.Equal(12m, row.Proposal.Amount);
        if (unresolved)
        {
            Assert.Equal("category_unresolved", Assert.Single(row.Issues).Code);
            await Assert.ThrowsAsync<DomainValidationException>(() => f.Service.FreezeAsync(Owner, draft.Id, 3, default));
        }
        else
        {
            Assert.Empty(row.Issues);
            if (explicitCategory)
                await f.Service.CorrectAsync(Owner, draft.Id, new(3, [new(1, Note: "fixed again")]), default);
            var frozen = Assert.Single((await f.Service.FreezeAsync(Owner, draft.Id, explicitCategory ? 4 : 3, default)).Rows);
            Assert.Equal(explicitCategory ? selected.Id : f.Income, frozen.Command.CategoryId);
            Assert.Equal("income", frozen.Command.TransactionType);
        }
    }
    [Fact]
    public async Task Note_repair_does_not_accept_explicit_category_of_wrong_regenerated_type()
    {
        var f = await Fixture.Create();
        var draft = await f.Service.CreateUploadAsync(Owner, f.Upload("date,amount,note\n2026-10-01,12," + new string('n', 1001) + "\n"), default);
        await f.Service.PreviewAsync(Owner, draft.Id, f.Mapping(1) with { Mapping = f.Mapping(1).Mapping with { NoteColumn = 2 } }, default);
        await Assert.ThrowsAsync<DomainValidationException>(() => f.Service.CorrectAsync(Owner, draft.Id, new(2, [new(1, CategoryId: f.Expense, Note: "fixed")]), default));
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Hard_duplicate_with_unknown_category_can_be_settled_independently_of_new_row(bool exclude)
    {
        var f = await Fixture.Create();
        f.Store.HardMatch = new(ImportIdentityV1.FinancialFingerprint(new(new(2026, 10, 1), "expense", 12, "THB", null)), Guid.NewGuid());
        f.Store.HardMatchKey = ImportIdentityV1.SourceIdentity(f.Source, "ID-1", "", 1);
        var expense = (await f.Categories.FindAsync(Owner, f.Expense, default))!;
        await f.Categories.TryUpdateAsync(Owner, expense.Update("Unique selected", "expense", 1, f.Clock.Now), 1, default);
        var draft = await f.Service.CreateUploadAsync(Owner, f.Upload("date,amount,category,id\n2026-10-01,-12,Unknown,ID-1\n2026-10-02,-13,Unique selected,ID-2\n"), default);
        var preview = await f.Service.PreviewAsync(Owner, draft.Id, f.Mapping(1) with { Mapping = f.Mapping(1).Mapping with { CategoryColumn = 2, ExternalIdColumn = 3 } }, default);
        Assert.Equal(1, preview.IssueCount);
        var rows = (await f.Service.ListRowsAsync(Owner, draft.Id, null, 50, default)).Rows;
        Assert.Equal("source_duplicate", rows[0].IdentityReview?.Code);
        Assert.Equal("category_unresolved", Assert.Single(rows[0].Issues).Code);
        await Assert.ThrowsAsync<DomainValidationException>(() => f.Service.FreezeAsync(Owner, draft.Id, 2, default));
        var corrected = await f.Service.CorrectAsync(Owner, draft.Id, new(2, [new(1, CategoryId: exclude ? null : f.Expense, Excluded: exclude)]), default);
        var frozen = await f.Service.FreezeAsync(Owner, draft.Id, corrected.Version, default);
        Assert.Equal(2, frozen.Rows.Length); Assert.Equal(exclude, frozen.Rows[0].Excluded);
        Assert.Equal("13", frozen.Rows[1].Command.Amount);
    }
    [Theory]
    [InlineData("archived")]
    [InlineData("type")]
    [InlineData("foreign")]
    public async Task Freeze_rechecks_category_snapshot_after_preview(string change)
    {
        var f = await Fixture.Create();
        var draft = await f.Service.CreateUploadAsync(Owner, f.Upload(), default);
        await f.Service.PreviewAsync(Owner, draft.Id, f.Mapping(1), default);
        var selected = (await f.Categories.FindAsync(Owner, f.Expense, default))!;
        if (change == "foreign")
        {
            var foreign = new UserIdentity("Issuer", "subject");
            var category = Category.Create(OwnerKey.Create(foreign.Issuer, foreign.Subject), "Foreign", "expense", f.Clock.Now);
            await f.Categories.CreateAsync(foreign, category, default);
            var rows = f.Store.Rows[draft.Id].ToArray(); rows[0] = rows[0] with { CategoryId = category.Id }; f.Store.Rows[draft.Id] = rows;
            await Assert.ThrowsAsync<LedgerNotFoundException>(() => f.Service.FreezeAsync(Owner, draft.Id, 2, default));
        }
        else
        {
            var updated = change == "archived" ? selected.Archive(1, f.Clock.Now) : selected.Update(selected.Name, "income", 1, f.Clock.Now);
            Assert.True(await f.Categories.TryUpdateAsync(Owner, updated, 1, default));
            await Assert.ThrowsAsync<DomainValidationException>(() => f.Service.FreezeAsync(Owner, draft.Id, 2, default));
        }
        Assert.Equal(2, (await f.Service.GetDraftAsync(Owner, draft.Id, default)).Version);
    }
    [Fact]
    public async Task Maximum_size_freeze_resolves_categories_once_with_representative_read_latency()
    {
        DelayedCategories? measured = null;
        var f = await Fixture.Create(categories => measured = new DelayedCategories(categories));
        var csv = "date,amount\n" + string.Concat(Enumerable.Repeat("2026-10-01,-12\n", 5000));
        var draft = await f.Service.CreateUploadAsync(Owner, f.Upload(csv), default);
        await f.Service.PreviewAsync(Owner, draft.Id, f.Mapping(1), default);
        measured!.Reads = 0;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var frozen = await f.Service.FreezeAsync(Owner, draft.Id, 2, deadline.Token);
        Assert.Equal(5000, frozen.Rows.Length);
        Assert.InRange(measured.Reads, 1, 2);
    }
    private sealed class DelayedCategories(ICategoryRepository inner) : ICategoryRepository
    {
        public int Reads;
        private async Task Delay(CancellationToken ct) { Reads++; await Task.Delay(5, ct); }
        public async Task<IReadOnlyList<Category>> ListAsync(UserIdentity owner, string? type, bool archived, CancellationToken ct)
        { await Delay(ct); return await inner.ListAsync(owner, type, archived, ct); }
        public async Task<Category?> FindAsync(UserIdentity owner, Guid id, CancellationToken ct)
        { await Delay(ct); return await inner.FindAsync(owner, id, ct); }
        public Task CreateAsync(UserIdentity owner, Category category, CancellationToken ct) => inner.CreateAsync(owner, category, ct);
        public Task<bool> TryUpdateAsync(UserIdentity owner, Category category, long version, CancellationToken ct) => inner.TryUpdateAsync(owner, category, version, ct);
    }
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 10, 24, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
    private sealed record Fixture(ImportPreparationService Service, Store Store, Clock Clock, Guid Account, Guid Source, Guid Income, Guid Expense, InMemoryCategoryRepository Categories)
    {
        public UploadStatementCommand Upload(string csv = "date,amount\n2026-10-01,-12\n") => new(Guid.NewGuid(), Source, Account, "statement.csv", Convert.ToBase64String(Encoding.UTF8.GetBytes(csv)));
        public PreviewStatementCommand Mapping(long version) => new(version, new(0, "yyyy-MM-dd", ImportNumberConvention.InvariantDecimal, ImportAmountMode.SignedPositiveIncome, AmountColumn: 1), Income, Expense);
        public static async Task<Fixture> Create(Func<ICategoryRepository, ICategoryRepository>? decorate = null)
        {
            var clock = new Clock(); var store = new Store(); var accounts = new InMemoryFinancialAccountRepository(); var categories = new InMemoryCategoryRepository();
            var account = FinancialAccount.Create(OwnerKey.Create(Owner.Issuer, Owner.Subject), "Wallet", "cash", CurrencyCode.Create("THB"), MoneyAmount.Create(0), clock.Now);
            var income = Category.Create(OwnerKey.Create(Owner.Issuer, Owner.Subject), "Income", "income", clock.Now);
            var expense = Category.Create(OwnerKey.Create(Owner.Issuer, Owner.Subject), "Food", "expense", clock.Now);
            await accounts.CreateAsync(Owner, account, default); await categories.CreateAsync(Owner, income, default); await categories.CreateAsync(Owner, expense, default);
            store.Source = new(Guid.NewGuid(), account.Id, "Bank", 1);
            return new(new(store, store, store, accounts, decorate?.Invoke(categories) ?? categories, new InMemoryLedgerWriteCoordinator(), clock), store, clock, account.Id, store.Source.Id, income.Id, expense.Id, categories);
        }
    }
    private sealed class Store : IImportPreparationRepository, IImportSourceRepository, IImportDuplicateReader
    {
        public ImportSourceView Source = null!;
        public ImportCandidateBaseline Candidates = new(0, []);
        public ImportHardIdentityMatch? HardMatch;
        public string? HardMatchKey;
        public Task<IReadOnlyDictionary<string, ImportHardIdentityMatch>> ReadIdentitiesAsync(UserIdentity owner, Guid account, Guid source, IReadOnlyCollection<string> keys, CancellationToken ct) => Task.FromResult<IReadOnlyDictionary<string, ImportHardIdentityMatch>>(HardMatch is null ? new Dictionary<string, ImportHardIdentityMatch>() : keys.Where(x => HardMatchKey is null || x == HardMatchKey).ToDictionary(x => x, _ => HardMatch));
        public Dictionary<Guid, (UserIdentity Owner, ImportDraftData Data)> Drafts = [];
        public Dictionary<Guid, byte[]> Uploads = [];
        public Dictionary<Guid, IReadOnlyList<ImportStoredRow>> Rows = [];
        public Task TouchOwnerAsync(UserIdentity owner, CancellationToken ct) => Task.CompletedTask;
        public Task<int> CountUnconfirmedAsync(UserIdentity owner, DateTimeOffset now, CancellationToken ct) => Task.FromResult(Drafts.Values.Count(x => x.Owner == owner && !x.Data.Canceled && x.Data.View.State != ImportDraftState.Confirmed && x.Data.View.ExpiresAt > now));
        public Task<ImportDraftData?> FindOperationAsync(UserIdentity owner, Guid id, CancellationToken ct) => Task.FromResult<ImportDraftData?>(Drafts.Values.FirstOrDefault(x => x.Owner == owner && x.Data.OperationId == id).Data);
        public Task<ImportDraftData?> FindAsync(UserIdentity owner, Guid id, CancellationToken ct) => Task.FromResult(Drafts.TryGetValue(id, out var d) && d.Owner == owner ? d.Data : null);
        public Task<byte[]?> ReadUploadAsync(UserIdentity owner, Guid id, CancellationToken ct) => Task.FromResult(Uploads.GetValueOrDefault(id));
        public Task InsertAsync(UserIdentity owner, ImportDraftData draft, byte[] bytes, CancellationToken ct) { Drafts.Add(draft.View.Id, (owner, draft)); Uploads.Add(draft.View.Id, bytes); return Task.CompletedTask; }
        public Task ReplaceAsync(UserIdentity owner, ImportDraftData draft, long version, bool removeUpload, CancellationToken ct) { Drafts[draft.View.Id] = (owner, draft); if (removeUpload) Uploads.Remove(draft.View.Id); return Task.CompletedTask; }
        public Task<IReadOnlyList<ImportStoredRow>> ReadRowsAsync(UserIdentity owner, Guid id, CancellationToken ct) => Task.FromResult(Rows.GetValueOrDefault(id) ?? (IReadOnlyList<ImportStoredRow>)[]);
        public Task ReplaceRowsAsync(UserIdentity owner, ImportDraftData draft, IReadOnlyList<ImportStoredRow> rows, CancellationToken ct) { Rows[draft.View.Id] = rows; return Task.CompletedTask; }
        public Task CleanupExpiredAsync(DateTimeOffset now, CancellationToken ct) { foreach (var d in Drafts.Values.Where(x => x.Data.View.State != ImportDraftState.Confirmed && x.Data.View.ExpiresAt <= now)) { Uploads.Remove(d.Data.View.Id); Rows.Remove(d.Data.View.Id); } return Task.CompletedTask; }
        Task<ImportSourceView?> IImportSourceRepository.FindAsync(UserIdentity owner, Guid id, CancellationToken ct) => Task.FromResult(owner == Owner && id == Source.Id ? Source : null);
        public Task<IReadOnlyList<ImportSourceView>> ListAsync(UserIdentity owner, Guid account, CancellationToken ct) => Task.FromResult<IReadOnlyList<ImportSourceView>>([Source]);
        public Task SaveAsync(UserIdentity owner, ImportSourceView source, long v, CancellationToken ct) => throw new NotImplementedException();
        public Task ArchiveAsync(UserIdentity owner, Guid id, long v, CancellationToken ct) => throw new NotImplementedException();
        public Task<IReadOnlyList<ImportMappingProfileView>> ListProfilesAsync(UserIdentity owner, Guid id, CancellationToken ct) => Task.FromResult<IReadOnlyList<ImportMappingProfileView>>([]);
        public Task<ImportMappingProfileView?> FindProfileAsync(UserIdentity owner, Guid id, CancellationToken ct) => Task.FromResult<ImportMappingProfileView?>(null);
        public Task SaveProfileAsync(UserIdentity owner, ImportMappingProfileView profile, long v, CancellationToken ct) => throw new NotImplementedException();
        public Task DeleteProfileAsync(UserIdentity owner, Guid source, Guid id, long v, CancellationToken ct) => throw new NotImplementedException();
        public Task<IReadOnlyDictionary<string, ImportCandidateBaseline>> ReadAsync(UserIdentity owner, Guid account, Guid source, IReadOnlyCollection<string> fingerprints, CancellationToken ct) => Task.FromResult<IReadOnlyDictionary<string, ImportCandidateBaseline>>(fingerprints.ToDictionary(x => x, _ => Candidates));
    }
}
