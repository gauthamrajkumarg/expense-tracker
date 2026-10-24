using ExpenseTracker.Application.Accounts;
using ExpenseTracker.Application.Identity;
using ExpenseTracker.Application.Ledger;
using ExpenseTracker.Domain.Common;
using ExpenseTracker.Domain.Imports;
namespace ExpenseTracker.Application.Imports;

public sealed class ImportSourceService(IImportSourceRepository repository, IFinancialAccountRepository accounts, ILedgerWriteCoordinator writes)
{
    public async Task<IReadOnlyList<ImportSourceView>> ListAsync(UserIdentity owner, Guid accountId, CancellationToken ct)
    { await Account(owner, accountId, ct); return await repository.ListAsync(owner, accountId, ct); }
    public Task<ImportSourceView> SaveSourceAsync(UserIdentity owner, SaveImportSourceCommand command, CancellationToken ct) => writes.ExecuteAsync(async token =>
    {
        await Account(owner, command.AccountId, token);
        if (command.Id == Guid.Empty || command.ExpectedVersion < 0) throw new DomainValidationException("source", "The import source is invalid.");
        if (command.ExpectedVersion > 0)
        {
            var existing = await repository.FindAsync(owner, command.Id, token) ?? throw new LedgerNotFoundException();
            if (existing.AccountId != command.AccountId) throw new LedgerConflictException("The source account cannot change.");
            ResourceName.RequireVersion(command.ExpectedVersion, existing.Version);
        }
        var source = new ImportSourceView(command.Id, command.AccountId, ResourceName.Validate(command.Label), checked(command.ExpectedVersion + 1));
        await repository.SaveAsync(owner, source, command.ExpectedVersion, token); return source;
    }, ct);
    public Task<ImportMappingProfileView> SaveProfileAsync(UserIdentity owner, Guid sourceId, SaveImportProfileCommand command, CancellationToken ct) => writes.ExecuteAsync(async token =>
    {
        var source = await repository.FindAsync(owner, sourceId, token) ?? throw new LedgerNotFoundException();
        await Account(owner, source.AccountId, token);
        if (command.Id == Guid.Empty || command.ExpectedVersion < 0) throw new DomainValidationException("profile", "The import profile is invalid.");
        // Use the authoritative mapping validator on a bounded synthetic matrix; no statement data is retained.
        ImportRowParser.Parse(new(Enumerable.Repeat("", ImportLimits.MaxColumns).ToArray(), [], []), command.Mapping, "THB");
        if (command.ExpectedVersion > 0)
        {
            var current = await repository.FindProfileAsync(owner, command.Id, token) ?? throw new LedgerNotFoundException();
            if (current.SourceId != sourceId || current.AccountId != source.AccountId) throw new LedgerNotFoundException();
            ResourceName.RequireVersion(command.ExpectedVersion, current.Version);
        }
        var profile = new ImportMappingProfileView(command.Id, sourceId, source.AccountId, ResourceName.Validate(command.Label), command.Mapping, checked(command.ExpectedVersion + 1));
        await repository.SaveProfileAsync(owner, profile, command.ExpectedVersion, token); return profile;
    }, ct);
    public async Task<IReadOnlyList<ImportMappingProfileView>> ListProfilesAsync(UserIdentity owner, Guid sourceId, CancellationToken ct)
    { _ = await repository.FindAsync(owner, sourceId, ct) ?? throw new LedgerNotFoundException(); return await repository.ListProfilesAsync(owner, sourceId, ct); }
    public async Task ArchiveSourceAsync(UserIdentity owner, Guid id, long expectedVersion, CancellationToken ct) =>
        await writes.ExecuteAsync(async token => { _ = await repository.FindAsync(owner, id, token) ?? throw new LedgerNotFoundException(); await repository.ArchiveAsync(owner, id, expectedVersion, token); return true; }, ct);
    public async Task DeleteProfileAsync(UserIdentity owner, Guid sourceId, Guid profileId, long expectedVersion, CancellationToken ct) =>
        await writes.ExecuteAsync(async token => { _ = await repository.FindAsync(owner, sourceId, token) ?? throw new LedgerNotFoundException(); await repository.DeleteProfileAsync(owner, sourceId, profileId, expectedVersion, token); return true; }, ct);
    private async Task Account(UserIdentity owner, Guid id, CancellationToken ct)
    { var account = await accounts.FindAsync(owner, id, ct) ?? throw new LedgerNotFoundException(); if (account.IsArchived) throw new DomainValidationException("accountId", "The account is archived."); }
}
