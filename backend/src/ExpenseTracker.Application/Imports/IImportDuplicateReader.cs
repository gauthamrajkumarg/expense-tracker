using ExpenseTracker.Application.Identity;
namespace ExpenseTracker.Application.Imports;

public interface IImportDuplicateReader
{
    Task<IReadOnlyDictionary<string, ImportHardIdentityMatch>> ReadIdentitiesAsync(UserIdentity owner, Guid accountId, Guid sourceId,
        IReadOnlyCollection<string> sourceIdentityKeys, CancellationToken ct);
    Task<IReadOnlyDictionary<string, ImportCandidateBaseline>> ReadAsync(UserIdentity owner, Guid accountId, Guid sourceId,
        IReadOnlyCollection<string> fingerprints, CancellationToken ct);
}
public interface IImportSourceRepository
{
    Task<IReadOnlyList<ImportSourceView>> ListAsync(UserIdentity owner, Guid accountId, CancellationToken ct);
    Task<ImportSourceView?> FindAsync(UserIdentity owner, Guid id, CancellationToken ct);
    Task SaveAsync(UserIdentity owner, ImportSourceView source, long expectedVersion, CancellationToken ct);
    Task ArchiveAsync(UserIdentity owner, Guid id, long expectedVersion, CancellationToken ct);
    Task<IReadOnlyList<ImportMappingProfileView>> ListProfilesAsync(UserIdentity owner, Guid sourceId, CancellationToken ct);
    Task<ImportMappingProfileView?> FindProfileAsync(UserIdentity owner, Guid id, CancellationToken ct);
    Task SaveProfileAsync(UserIdentity owner, ImportMappingProfileView profile, long expectedVersion, CancellationToken ct);
    Task DeleteProfileAsync(UserIdentity owner, Guid sourceId, Guid id, long expectedVersion, CancellationToken ct);
}
