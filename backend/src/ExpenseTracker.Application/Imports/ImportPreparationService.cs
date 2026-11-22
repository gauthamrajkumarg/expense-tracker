using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ExpenseTracker.Application.Accounts;
using ExpenseTracker.Application.Categories;
using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Ledger;
using ExpenseTracker.Application.Transactions;
using ExpenseTracker.Domain.Accounts;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Imports;
using ExpenseTracker.Domain.Money;

namespace ExpenseTracker.Application.Imports;

public sealed class ImportPreparationService(IImportPreparationRepository repository, IImportSourceRepository sources,
    IImportDuplicateReader duplicates, IFinancialAccountRepository accounts, ICategoryRepository categories,
    ILedgerWriteCoordinator writes, TimeProvider clock) : IImportPreparationAccess
{
    public async Task<ImportDraftView> CreateUploadAsync(UserIdentity owner, UploadStatementCommand command, CancellationToken ct)
    {
        if (command.OperationId == Guid.Empty || command.SourceId == Guid.Empty || command.AccountId == Guid.Empty) throw Invalid("operationId");
        if (string.IsNullOrWhiteSpace(command.DisplayFilename) || command.DisplayFilename.Length > 200 || command.DisplayFilename.Any(char.IsControl)) throw Invalid("filename");
        var bytes = Decode(command.Base64);
        var statement = CsvStatementParser.Parse(bytes);
        if (statement.Rows.Count == 0) throw Invalid("csv");
        var fingerprint = Hash(new { command.SourceId, command.AccountId, command.DisplayFilename, Bytes = Convert.ToHexString(SHA256.HashData(bytes)) });
        return await writes.ExecuteAsync(async token =>
        {
            await repository.TouchOwnerAsync(owner, token);
            var existing = await repository.FindOperationAsync(owner, command.OperationId, token);
            if (existing is not null)
            {
                if (existing.RequestFingerprint != fingerprint) throw Changed();
                if (existing.View.State != ImportDraftState.Confirmed && existing.View.ExpiresAt <= clock.GetUtcNow())
                {
                    await repository.CleanupExpiredAsync(clock.GetUtcNow(), token);
                    return existing.View with { State = ImportDraftState.Expired };
                }
                return existing.View;
            }
            await RequireReferences(owner, command.SourceId, command.AccountId, token);
            if (await repository.CountUnconfirmedAsync(owner, clock.GetUtcNow(), token) >= 3) throw Changed();
            var draft = new ImportDraftData(new(Guid.NewGuid(), command.SourceId, command.AccountId, ImportDraftState.Uploaded,
                1, clock.GetUtcNow() + ImportLimits.DraftLifetime, statement.Rows.Count, 0,
                statement.Headers.Select((header, index) => new ImportColumnView(index, header, statement.HeaderLabels[index])).ToImmutableArray()), command.OperationId, fingerprint, ImportIdentityV1.StatementDigest(statement));
            await repository.InsertAsync(owner, draft, bytes, token);
            return draft.View;
        }, ct);
    }

    public async Task<ImportDraftView> GetDraftAsync(UserIdentity owner, Guid draftId, CancellationToken ct) => (await Load(owner, draftId, ct)).View;

    public Task<ImportDraftView> PreviewAsync(UserIdentity owner, Guid draftId, PreviewStatementCommand command, CancellationToken ct) =>
        writes.ExecuteAsync(async token =>
        {
            var draft = await Editable(owner, draftId, command.ExpectedVersion, token);
            var account = await RequireReferences(owner, draft.View.SourceId, draft.View.AccountId, token);
            if (command.ProfileId is { } profileId)
            {
                var profile = await sources.FindProfileAsync(owner, profileId, token) ?? throw new LedgerNotFoundException();
                if (profile.SourceId != draft.View.SourceId || profile.AccountId != draft.View.AccountId || profile.Version != command.ProfileVersion || profile.Mapping != command.Mapping) throw Changed();
            }
            await RequireCategory(owner, command.IncomeCategoryId, "income", token);
            await RequireCategory(owner, command.ExpenseCategoryId, "expense", token);
            var bytes = await repository.ReadUploadAsync(owner, draftId, token) ?? throw new ImportDraftExpiredException();
            var parsed = ImportRowParser.Parse(CsvStatementParser.Parse(bytes), command.Mapping, account.Currency.Value);
            var available = await categories.ListAsync(owner, null, false, token);
            var rows = new List<ImportStoredRow>(parsed.Count);
            foreach (var row in parsed)
            {
                var issues = row.Issues.ToList();
                var type = row.Financial?.TransactionType ?? "expense";
                Guid? categoryId = type == "income" ? command.IncomeCategoryId : command.ExpenseCategoryId;
                var categoryWasResolved = false;
                if (command.Mapping.CategoryColumn.HasValue)
                {
                    var matching = available.Where(x => !x.IsArchived && x.Type == type && string.Equals(x.Name, row.Original.Category, StringComparison.Ordinal)).ToArray();
                    if (matching.Length == 1) { categoryId = matching[0].Id; categoryWasResolved = true; }
                    else if (!command.AcknowledgeDefaultCategory) { categoryId = null; issues.Add(new("category_unresolved", "category")); }
                }
                if (row.Original.ExternalId?.Length > 200 || row.Original.ExternalId?.Any(char.IsControl) == true) issues.Add(new("external_id_invalid", "externalId"));
                var preview = new ImportPreviewRow(row.RowNumber, row.Original, row.Financial, issues.ToImmutableArray(), false, false,
                    ImportDuplicateDecision.Unreviewed, new(0, []));
                rows.Add(new(preview, categoryId, row.Original.Note, Guid.Empty,
                    ImportIdentityV1.SourceIdentity(draft.View.SourceId, row.Original.ExternalId, draft.StatementDigest, row.RowNumber),
                    row.Financial is null ? null : ImportIdentityV1.FinancialFingerprint(row.Financial), categoryWasResolved));
            }
            rows = await Baselines(owner, draft, rows, token);
            var updated = Advance(draft, rows) with { Mapping = command };
            await Persist(owner, updated, rows, draft.View.Version, false, token);
            return updated.View;
        }, ct);

    public async Task<ImportRowPage> ListRowsAsync(UserIdentity owner, Guid draftId, string? cursor, int limit, CancellationToken ct)
    {
        var draft = await Load(owner, draftId, ct);
        if (limit is < 1 or > ImportLimits.MaxPageSize) throw Invalid("limit");
        var after = 0;
        if (cursor is not null)
        {
            try
            {
                var parts = Encoding.UTF8.GetString(Convert.FromBase64String(cursor)).Split(':');
                if (parts.Length != 3 || Guid.ParseExact(parts[0], "N") != draftId || long.Parse(parts[1], CultureInfo.InvariantCulture) != draft.View.Version) throw Changed();
                after = int.Parse(parts[2], CultureInfo.InvariantCulture);
                if (after is < 1 or > ImportLimits.MaxDataRows) throw Invalid("cursor");
            }
            catch (Exception error) when (error is FormatException or OverflowException) { throw Invalid("cursor"); }
        }
        var all = await repository.ReadRowsAsync(owner, draftId, ct);
        var rows = all.Where(x => x.Preview.RowNumber > after).OrderBy(x => x.Preview.RowNumber).Take(limit + 1).ToArray();
        var page = rows.Take(limit).Select(x => x.Preview with { CategoryId = x.CategoryId, Note = x.Note }).ToImmutableArray();
        var next = rows.Length > limit ? Convert.ToBase64String(Encoding.UTF8.GetBytes($"{draftId:N}:{draft.View.Version}:{page[^1].RowNumber}")) : null;
        // The second root read prevents mixed-version rows from being returned under a stale cursor.
        if ((await Load(owner, draftId, ct)).View.Version != draft.View.Version) throw Changed();
        return new(draftId, draft.View.Version, page, next);
    }

    public Task<ImportDraftView> CorrectAsync(UserIdentity owner, Guid draftId, CorrectImportRowsCommand command, CancellationToken ct) =>
        writes.ExecuteAsync(async token =>
        {
            if (command.Rows.Count is < 1 or > ImportLimits.MaxCorrectionRows || command.Rows.Select(x => x.RowNumber).Distinct().Count() != command.Rows.Count
                || JsonSerializer.SerializeToUtf8Bytes(command).Length > ImportLimits.MaxCorrectionRequestBytes) throw Invalid("rows");
            var draft = await Editable(owner, draftId, command.ExpectedVersion, token);
            if (draft.Mapping is null || draft.View.State != ImportDraftState.Prepared) throw Changed();
            var account = await RequireReferences(owner, draft.View.SourceId, draft.View.AccountId, token);
            var rows = (await repository.ReadRowsAsync(owner, draftId, token)).ToList();
            if (rows.Count != draft.View.RowCount) throw new ImportDraftExpiredException();
            foreach (var correction in command.Rows)
            {
                var index = rows.FindIndex(x => x.Preview.RowNumber == correction.RowNumber);
                if (index < 0 || !Enum.IsDefined(correction.DuplicateDecision)) throw Invalid("rows");
                var current = rows[index];
                if (correction.Excluded)
                {
                    rows[index] = current with
                    {
                        Preview = current.Preview with
                        {
                            Excluded = true,
                            DuplicateDecision = correction.DuplicateDecision
                        }
                    };
                    continue;
                }
                var proposal = correction.Financial ?? current.Preview.Proposal;
                var note = correction.Note ?? current.Note;
                if (note?.Length > 1000) throw Invalid("note");
                if (proposal is null && correction.Note is not null)
                    proposal = ParseOriginalFinancial(current.Preview.Original, draft.Mapping.Mapping, account.Currency.Value);
                var issues = current.Preview.Issues.ToList();
                if (correction.Financial is not null)
                {
                    ValidateFinancial(correction.Financial, account.Currency.Value);
                    issues.RemoveAll(x => x.Field is "date" or "amount" or "currency" or "merchant");
                }
                var categoryId = correction.CategoryId ?? current.CategoryId;
                var regenerated = correction.Financial is null && current.Preview.Proposal is null && proposal is not null;
                if (regenerated && correction.CategoryId is null)
                {
                    categoryId = await ResolveRegeneratedCategory(owner, draft.Mapping, current, proposal!, token);
                    issues.RemoveAll(x => x.Field == "category");
                    if (categoryId is null) issues.Add(new("category_unresolved", "category"));
                }
                if (proposal is not null)
                {
                    if (!regenerated) categoryId ??= proposal.TransactionType == "income" ? draft.Mapping.IncomeCategoryId : draft.Mapping.ExpenseCategoryId;
                    if (correction.Financial is not null && correction.CategoryId is null && current.Preview.Proposal?.TransactionType != proposal.TransactionType)
                        categoryId = proposal.TransactionType == "income" ? draft.Mapping.IncomeCategoryId : draft.Mapping.ExpenseCategoryId;
                    if (categoryId.HasValue) await RequireCategory(owner, categoryId.Value, proposal.TransactionType, token);
                    if (correction.CategoryId.HasValue) issues.RemoveAll(x => x.Field == "category");
                }
                if (correction.Note is not null) issues.RemoveAll(x => x.Field == "note");
                var fingerprint = proposal is null ? null : ImportIdentityV1.FinancialFingerprint(proposal);
                var baseline = current.Preview.CandidateBaseline;
                if (fingerprint != current.FinancialFingerprint && fingerprint is not null)
                {
                    var candidates = await duplicates.ReadAsync(owner, draft.View.AccountId, draft.View.SourceId, [fingerprint], token);
                    baseline = candidates.GetValueOrDefault(fingerprint) ?? new(0, []);
                    // A changed proposal must be displayed before a decision can approve its new matches.
                    if (baseline.CandidateTransactionIds.Length > 0 && correction.DuplicateDecision != ImportDuplicateDecision.Unreviewed) throw Changed();
                }
                rows[index] = current with
                {
                    CategoryId = categoryId,
                    Note = note,
                    FinancialFingerprint = fingerprint,
                    Preview = current.Preview with
                    {
                        Proposal = proposal,
                        Issues = issues.ToImmutableArray(),
                        CorrectionApplied = current.Preview.CorrectionApplied || correction.Financial is not null || correction.CategoryId.HasValue || correction.Note is not null,
                        Excluded = correction.Excluded,
                        DuplicateDecision = correction.DuplicateDecision,
                        CandidateBaseline = baseline
                    }
                };
            }
            rows = await IdentityReviews(owner, draft, rows, token);
            var updated = Advance(draft, rows);
            await Persist(owner, updated, rows, draft.View.Version, false, token);
            return updated.View;
        }, ct);

    public async Task CancelDraftAsync(UserIdentity owner, Guid draftId, long expectedVersion, CancellationToken ct) =>
        await writes.ExecuteAsync(async token =>
        {
            var draft = await Editable(owner, draftId, expectedVersion, token);
            var canceled = draft with { Canceled = true, View = draft.View with { State = ImportDraftState.Expired, Version = checked(expectedVersion + 1), RowCount = 0, IssueCount = 0 }, Mapping = null };
            await Persist(owner, canceled, [], expectedVersion, true, token);
            return true;
        }, ct);

    public Task<FrozenImportDraft> FreezeAsync(UserIdentity owner, Guid draftId, long expectedVersion, CancellationToken ct) =>
        writes.ExecuteAsync(async token =>
        {
            var draft = await Editable(owner, draftId, expectedVersion, token);
            if (draft.Mapping is null || draft.View.State != ImportDraftState.Prepared) throw Changed();
            var account = await RequireReferences(owner, draft.View.SourceId, draft.View.AccountId, token);
            var rows = (await repository.ReadRowsAsync(owner, draftId, token)).ToList();
            if (rows.Count != draft.View.RowCount) throw new ImportDraftExpiredException();
            // Resolve the owner-visible category snapshot once inside this transaction.
            // Keep archived entries so missing and invalid references retain their errors.
            var categorySnapshot = (await categories.ListAsync(owner, null, true, token)).ToDictionary(category => category.Id);
            var prepared = ImmutableArray.CreateBuilder<ImportPreparedRow>(rows.Count);
            for (var i = 0; i < rows.Count; i++)
            {
                var row = rows[i]; var p = row.Preview; var financial = p.Proposal;
                if (!p.Excluded)
                {
                    if (p.Issues.Length > 0 || financial is null || !row.CategoryId.HasValue ||
                        p.CandidateBaseline.CandidateTransactionIds.Length > 0 && p.DuplicateDecision == ImportDuplicateDecision.Unreviewed && p.IdentityReview?.Code != "source_duplicate") throw Invalid("rows");
                    ValidateFinancial(financial, account.Currency.Value);
                    if (!categorySnapshot.TryGetValue(row.CategoryId.Value, out var category)) throw new LedgerNotFoundException();
                    if (category.IsArchived || category.Type != financial.TransactionType) throw Invalid("categoryId");
                }
                var operationId = row.OperationId == Guid.Empty ? Guid.NewGuid() : row.OperationId;
                var command = new CreateTransactionCommand(operationId, draft.View.AccountId, row.CategoryId ?? Guid.Empty,
                    financial?.TransactionType ?? "expense", financial?.Amount.ToString("0.############################", CultureInfo.InvariantCulture) ?? "0",
                    financial?.OccurredOn ?? default, row.Note, financial?.Currency ?? account.Currency.Value, financial?.Merchant,
                    !row.CategoryWasResolved && !p.CorrectionApplied && IsSystemFallback(row.CategoryId, financial?.TransactionType)
                        ? Domain.Transactions.TransactionAssignmentSource.Uncategorized
                        : Domain.Transactions.TransactionAssignmentSource.Import);
                var frozenRow = new ImportPreparedRow(p.RowNumber, operationId, row.SourceIdentityKey, row.FinancialFingerprint ?? "",
                    p.CandidateBaseline, command, p.Original, p.CorrectionApplied, p.Excluded, p.DuplicateDecision);
                prepared.Add(frozenRow); rows[i] = row with { OperationId = operationId };
            }
            var approved = prepared.ToImmutable();
            var fingerprint = Hash(new { draft.View.Id, draft.View.SourceId, draft.View.AccountId, Version = expectedVersion, Rows = approved });
            var updated = draft with { View = draft.View with { State = ImportDraftState.Confirmed, Version = checked(expectedVersion + 1) }, ConfirmationFingerprint = fingerprint };
            await Persist(owner, updated, rows, expectedVersion, true, token);
            return new FrozenImportDraft(draftId, draft.View.SourceId, draft.View.AccountId, updated.View.Version, approved, fingerprint);
        }, ct);

    private static bool IsSystemFallback(Guid? categoryId, string? type) => categoryId == (type == "income"
        ? Guid.Parse("00000000-0000-0000-0000-000000000003")
        : Guid.Parse("00000000-0000-0000-0000-000000000004"));

    private async Task<ImportDraftData> Load(UserIdentity owner, Guid id, CancellationToken ct)
    {
        var draft = await repository.FindAsync(owner, id, ct) ?? throw new LedgerNotFoundException();
        if (draft.Canceled || draft.View.State == ImportDraftState.Expired) throw new ImportDraftExpiredException();
        if (draft.View.State != ImportDraftState.Confirmed && draft.View.ExpiresAt <= clock.GetUtcNow())
        {
            await repository.CleanupExpiredAsync(clock.GetUtcNow(), ct);
            throw new ImportDraftExpiredException();
        }
        return draft;
    }
    private async Task<ImportDraftData> Editable(UserIdentity owner, Guid id, long version, CancellationToken ct)
    {
        var draft = await Load(owner, id, ct); ResourceName.RequireVersion(version, draft.View.Version);
        if (draft.View.State == ImportDraftState.Confirmed) throw Changed();
        return draft;
    }
    private async Task<FinancialAccount> RequireReferences(UserIdentity owner, Guid sourceId, Guid accountId, CancellationToken ct)
    {
        var source = await sources.FindAsync(owner, sourceId, ct) ?? throw new LedgerNotFoundException();
        if (source.AccountId != accountId) throw new LedgerNotFoundException();
        var account = await accounts.FindAsync(owner, accountId, ct) ?? throw new LedgerNotFoundException();
        if (account.IsArchived) throw Invalid("accountId");
        return account;
    }
    private async Task RequireCategory(UserIdentity owner, Guid id, string type, CancellationToken ct)
    {
        var category = await categories.FindAsync(owner, id, ct) ?? throw new LedgerNotFoundException();
        if (category.IsArchived || category.Type != type) throw Invalid("categoryId");
    }
    private async Task<Guid?> ResolveRegeneratedCategory(UserIdentity owner, PreviewStatementCommand mapping,
        ImportStoredRow current, ImportFinancialData financial, CancellationToken ct)
    {
        if (current.CategoryId is { } selectedId)
        {
            var selected = await categories.FindAsync(owner, selectedId, ct) ?? throw new LedgerNotFoundException();
            if (selected.Type == financial.TransactionType) return selectedId;
        }
        if (mapping.Mapping.CategoryColumn.HasValue)
        {
            var available = await categories.ListAsync(owner, financial.TransactionType, false, ct);
            var matching = available.Where(x => !x.IsArchived && x.Type == financial.TransactionType
                && string.Equals(x.Name, current.Preview.Original.Category, StringComparison.Ordinal)).ToArray();
            if (matching.Length == 1) return matching[0].Id;
            if (!mapping.AcknowledgeDefaultCategory) return null;
        }
        return financial.TransactionType == "income" ? mapping.IncomeCategoryId : mapping.ExpenseCategoryId;
    }

    private static ImportFinancialData? ParseOriginalFinancial(ImportOriginalFields original, ImportMapping mapping, string currency)
    {
        // Reparse the retained financial source fields independently of repaired note validation.
        // Remap to separate columns so overlapping source mappings cannot overwrite provenance.
        var cells = new[] { original.Date, original.Amount ?? "", original.Debit ?? "", original.Credit ?? "", original.Currency ?? "", original.Merchant ?? "" };
        var financialMapping = mapping with
        {
            DateColumn = 0,
            AmountColumn = mapping.AmountColumn.HasValue ? 1 : null,
            DebitColumn = mapping.DebitColumn.HasValue ? 2 : null,
            CreditColumn = mapping.CreditColumn.HasValue ? 3 : null,
            CurrencyColumn = mapping.CurrencyColumn.HasValue ? 4 : null,
            MerchantColumn = mapping.MerchantColumn.HasValue ? 5 : null,
            CategoryColumn = null,
            ExternalIdColumn = null,
            NoteColumn = null
        };
        return ImportRowParser.Parse(new(new string[6], [new(1, cells)], []), financialMapping, currency)[0].Financial;
    }
    private async Task<List<ImportStoredRow>> Baselines(UserIdentity owner, ImportDraftData draft, List<ImportStoredRow> rows, CancellationToken ct)
    {
        var fingerprints = rows.Where(x => x.FinancialFingerprint is not null).Select(x => x.FinancialFingerprint!).Distinct(StringComparer.Ordinal).ToArray();
        var baselines = await duplicates.ReadAsync(owner, draft.View.AccountId, draft.View.SourceId, fingerprints, ct);
        rows = rows.Select(row => row with { Preview = row.Preview with { CandidateBaseline = row.FinancialFingerprint is { } key ? baselines.GetValueOrDefault(key) ?? new(0, []) : new(0, []) } }).ToList();
        return await IdentityReviews(owner, draft, rows, ct);
    }
    private async Task<List<ImportStoredRow>> IdentityReviews(UserIdentity owner, ImportDraftData draft, List<ImportStoredRow> rows, CancellationToken ct)
    {
        var matches = await duplicates.ReadIdentitiesAsync(owner, draft.View.AccountId, draft.View.SourceId, rows.Select(x => x.SourceIdentityKey).Distinct(StringComparer.Ordinal).ToArray(), ct);
        return rows.Select(row =>
        {
            var issues = row.Preview.Issues.Where(x => x.Code != "source_identity_conflict").ToImmutableArray();
            ImportIdentityReview? review = null;
            if (matches.TryGetValue(row.SourceIdentityKey, out var match))
            {
                var code = row.FinancialFingerprint == match.FinancialFingerprint ? "source_duplicate" : "source_identity_conflict";
                review = new(code, match.TransactionId);
                if (code == "source_identity_conflict") issues = issues.Add(new(code, "identity"));
            }
            return row with { Preview = row.Preview with { IdentityReview = review, Issues = issues } };
        }).ToList();
    }
    private async Task Persist(UserIdentity owner, ImportDraftData draft, IReadOnlyList<ImportStoredRow> rows, long version, bool removeUpload, CancellationToken ct)
    {
        if (JsonSerializer.SerializeToUtf8Bytes(rows).Length > ImportLimits.MaxPersistedPayloadBytes) throw Invalid("rows");
        await repository.ReplaceAsync(owner, draft, version, removeUpload, ct);
        await repository.ReplaceRowsAsync(owner, draft, rows, ct);
    }
    private static ImportDraftData Advance(ImportDraftData draft, IReadOnlyList<ImportStoredRow> rows) => draft with
    { View = draft.View with { State = ImportDraftState.Prepared, Version = checked(draft.View.Version + 1), RowCount = rows.Count, IssueCount = rows.Count(x => !x.Preview.Excluded && x.Preview.Issues.Length > 0) } };
    private static void ValidateFinancial(ImportFinancialData value, string currency)
    {
        if (CurrencyCode.Create(value.Currency).Value != currency || value.Currency != currency || value.Amount <= 0 || value.OccurredOn == default
            || value.TransactionType is not ("income" or "expense") || value.Merchant?.Length > 200 || value.Merchant?.Any(char.IsControl) == true) throw Invalid("financial");
    }
    private static byte[] Decode(string encoded)
    {
        if (string.IsNullOrEmpty(encoded) || encoded.Length > ((ImportLimits.MaxDecodedBytes + 2) / 3) * 4 || encoded.Length % 4 != 0) throw Invalid("base64");
        byte[] bytes;
        try { bytes = Convert.FromBase64String(encoded); } catch (FormatException) { throw Invalid("base64"); }
        if (bytes.Length is 0 or > ImportLimits.MaxDecodedBytes || Convert.ToBase64String(bytes) != encoded) throw Invalid("base64");
        return bytes;
    }
    private static string Hash<T>(T value) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
    private static DomainValidationException Invalid(string field) => new(field, "The import input is invalid.");
    private static LedgerConflictException Changed() => new("The import changed. Reload and retry with its current version.");
}
