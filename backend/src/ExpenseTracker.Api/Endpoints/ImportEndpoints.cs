using ExpenseTracker.Api.Contracts;
using ExpenseTracker.Application.Abstractions;
using ExpenseTracker.Application.Imports;
using ExpenseTracker.Application.Ledger;
using ExpenseTracker.Domain.Common;

namespace ExpenseTracker.Api.Endpoints;

public static class ImportEndpoints
{
    public static IEndpointRouteBuilder MapImportEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var g = endpoints.MapGroup("/api/imports").RequireAuthorization("AuthenticatedUser")
            .WithMetadata(new ImportRequestPolicy(false, false));
        g.MapGet("/sources", (Guid accountId, ICurrentUser user, ImportSourceService service, CancellationToken ct) => Run(async () => Results.Ok((await service.ListAsync(user.RequireIdentity(), accountId, ct)).Select(ImportSourceResponse.From).ToArray())))
            .Contract<ImportSourceResponse[]>("ListImportSources");
        g.MapPost("/sources", (ImportSourceRequest r, ICurrentUser u, ImportSourceService s, CancellationToken ct) => Run(async () =>
        {
            if (r.Version != 0) throw Invalid();
            return Results.Ok(ImportSourceResponse.From(await s.SaveSourceAsync(u.RequireIdentity(), new(r.Id, r.AccountId, r.Label), ct)));
        })).Contract<ImportSourceResponse>("CreateImportSource");
        g.MapPatch("/sources/{id:guid}", (Guid id, ImportSourceRequest r, ICurrentUser u, ImportSourceService s, CancellationToken ct) => Run(async () =>
        {
            if (r.Id != id || r.Version < 1) throw Invalid();
            return Results.Ok(ImportSourceResponse.From(await s.SaveSourceAsync(u.RequireIdentity(), new(id, r.AccountId, r.Label, r.Version), ct)));
        })).Contract<ImportSourceResponse>("UpdateImportSource");
        g.MapDelete("/sources/{id:guid}", (Guid id, long version, ICurrentUser u, ImportSourceService s, CancellationToken ct) => Run(async () =>
        { await s.ArchiveSourceAsync(u.RequireIdentity(), id, version, ct); return Results.NoContent(); })).Contract<object>("DeleteImportSource", 204);
        g.MapGet("/sources/{sourceId:guid}/profiles", (Guid sourceId, ICurrentUser u, ImportSourceService s, CancellationToken ct) => Run(async () => Results.Ok((await s.ListProfilesAsync(u.RequireIdentity(), sourceId, ct)).Select(ImportProfileResponse.From).ToArray())))
            .Contract<ImportProfileResponse[]>("ListImportProfiles");
        g.MapPost("/sources/{sourceId:guid}/profiles", (Guid sourceId, ImportProfileRequest r, ICurrentUser u, ImportSourceService s, CancellationToken ct) => Run(async () =>
        {
            if (r.Mapping is null || r.SourceId != sourceId || r.Version != 0) throw Invalid();
            return Results.Ok(ImportProfileResponse.From(await s.SaveProfileAsync(u.RequireIdentity(), sourceId, new(r.Id, r.Label, r.Mapping.ToMapping()), ct)));
        })).Contract<ImportProfileResponse>("CreateImportProfile");
        g.MapPatch("/profiles/{id:guid}", (Guid id, ImportProfileRequest r, ICurrentUser u, ImportSourceService s, CancellationToken ct) => Run(async () =>
        {
            if (r.Mapping is null || r.Id != id || r.Version < 1) throw Invalid();
            return Results.Ok(ImportProfileResponse.From(await s.SaveProfileAsync(u.RequireIdentity(), r.SourceId, new(id, r.Label, r.Mapping.ToMapping(), r.Version), ct)));
        })).Contract<ImportProfileResponse>("UpdateImportProfile");
        g.MapDelete("/profiles/{id:guid}", (Guid id, Guid sourceId, long version, ICurrentUser u, ImportSourceService s, CancellationToken ct) => Run(async () =>
        { await s.DeleteProfileAsync(u.RequireIdentity(), sourceId, id, version, ct); return Results.NoContent(); })).Contract<object>("DeleteImportProfile", 204);
        g.MapPost("/uploads", (ImportUploadRequest r, ICurrentUser u, IImportPreparationAccess s, CancellationToken ct) => Run(async () => Results.Ok(ImportDraftResponse.From(await s.CreateUploadAsync(u.RequireIdentity(), new(r.OperationId, r.SourceId, r.AccountId, r.DisplayFilename, r.Base64), ct)))))
            .WithMetadata(new ImportRequestPolicy(true, true))
            .RequireRateLimiting("ImportParse").Contract<ImportDraftResponse>("UploadImportStatement");
        g.MapGet("/drafts/{id:guid}", (Guid id, ICurrentUser u, IImportPreparationAccess s, CancellationToken ct) => Run(async () => Results.Ok(ImportDraftResponse.From(await s.GetDraftAsync(u.RequireIdentity(), id, ct)))))
            .Contract<ImportDraftResponse>("GetImportDraft");
        g.MapDelete("/drafts/{id:guid}", (Guid id, long version, ICurrentUser u, IImportPreparationAccess s, CancellationToken ct) => Run(async () =>
        { await s.CancelDraftAsync(u.RequireIdentity(), id, version, ct); return Results.NoContent(); })).Contract<object>("CancelImportDraft", 204);
        g.MapPost("/drafts/{id:guid}/preview", (Guid id, ImportPreviewRequest r, ICurrentUser u, IImportPreparationAccess s, CancellationToken ct) => Run(async () => Results.Ok(ImportDraftResponse.From(await s.PreviewAsync(u.RequireIdentity(), id,
            new(r.Version, (r.Mapping ?? throw Invalid()).ToMapping(), r.IncomeCategoryId, r.ExpenseCategoryId, r.ProfileId, r.ProfileVersion, r.AcknowledgeDefaultCategory), ct)))))
            .WithMetadata(new ImportRequestPolicy(true, false))
            .RequireRateLimiting("ImportParse").Contract<ImportDraftResponse>("PreviewImportStatement");
        g.MapGet("/drafts/{id:guid}/rows", (Guid id, ICurrentUser u, IImportPreparationAccess s, CancellationToken ct, string? cursor = null, int limit = 50) => Run(async () => Results.Ok(ImportRowsResponse.From(await s.ListRowsAsync(u.RequireIdentity(), id, cursor, limit, ct)))))
            .Contract<ImportRowsResponse>("ListImportPreviewRows");
        g.MapPatch("/drafts/{id:guid}/rows", (Guid id, ImportCorrectionsRequest r, ICurrentUser u, IImportPreparationAccess s, CancellationToken ct) => Run(async () =>
        {
            if (r.Rows is null || r.Rows.Length is < 1 or > 50 || r.Rows.Any(row => row is null)) throw Invalid();
            return Results.Ok(ImportDraftResponse.From(await s.CorrectAsync(u.RequireIdentity(), id, new(r.Version, r.Rows.Select(x => x.ToCorrection()).ToArray()), ct)));
        })).Contract<ImportDraftResponse>("CorrectImportRows");
        g.MapPost("/drafts/{id:guid}/confirm", (Guid id, ImportOperationRequest r, ICurrentUser u, ImportJobService s, CancellationToken ct) => Run(async () => Results.Ok(ImportJobResponse.From(await s.ConfirmAsync(u.RequireIdentity(), id, new(r.OperationId, r.Version), ct)))))
            .Contract<ImportJobResponse>("ConfirmImportDraft");
        g.MapGet("/jobs/{id:guid}", (Guid id, ICurrentUser u, ImportJobService s, CancellationToken ct) => Run(async () => Results.Ok(ImportJobResponse.From(await s.GetAsync(u.RequireIdentity(), id, ct)))))
            .Contract<ImportJobResponse>("GetImportJob");
        g.MapGet("/jobs/{id:guid}/rows", (Guid id, ICurrentUser u, ImportJobService s, CancellationToken ct, string? cursor = null, int limit = 50) => Run(async () => Results.Ok(ImportResultsResponse.From(await s.ListResultsAsync(u.RequireIdentity(), id, cursor, limit, ct)))))
            .Contract<ImportResultsResponse>("ListImportResults");
        g.MapPost("/jobs/{id:guid}/retry", (Guid id, ImportOperationRequest r, ICurrentUser u, ImportJobService s, CancellationToken ct) => Run(async () => Results.Ok(ImportJobResponse.From(await s.RetryAsync(u.RequireIdentity(), id, new(r.OperationId, r.Version), ct)))))
            .Contract<ImportJobResponse>("RetryImportJob");
        return endpoints;
    }
    private static DomainValidationException Invalid() => new("rows", "The import input is invalid.");
    private static async Task<IResult> Run(Func<Task<IResult>> action)
    {
        try { return await action(); }
        catch (DomainValidationException error) { return Results.ValidationProblem(new Dictionary<string, string[]> { [error.Field] = ["The import input is invalid."] }); }
        catch (LedgerNotFoundException) { return Results.Problem(statusCode: 404, title: "Resource not found."); }
        catch (LedgerConflictException) { return Results.Problem(statusCode: 409, title: "The resource could not be changed.", detail: "The import changed. Reload and retry with its current version."); }
        catch (ImportDraftExpiredException) { return Results.Problem(statusCode: 410, title: "The import draft has expired."); }
    }
    private static RouteHandlerBuilder Contract<T>(this RouteHandlerBuilder endpoint, string name, int success = 200) => endpoint
        .WithLedgerContract<T>(name, success).ProducesProblem(410).ProducesProblem(413).ProducesProblem(415).ProducesProblem(429);
}
