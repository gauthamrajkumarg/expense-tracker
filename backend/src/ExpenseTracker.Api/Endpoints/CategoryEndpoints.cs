using ExpenseTracker.Api.Contracts;
using ExpenseTracker.Application.Abstractions;
using ExpenseTracker.Application.Categories;

namespace ExpenseTracker.Api.Endpoints;

public static class CategoryEndpoints
{
    public static IEndpointRouteBuilder MapCategoryEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var categories = endpoints.MapGroup("/api/categories").RequireAuthorization("AuthenticatedUser");
        categories.MapGet("", (ICurrentUser currentUser, CategoryService service, CancellationToken cancellationToken,
            string? type = null, bool includeArchived = false) => LedgerEndpointResults.ExecuteAsync(async () =>
                Results.Ok((await service.ListAsync(currentUser.RequireIdentity(), type, includeArchived, cancellationToken))
                    .Select(CategoryResponse.FromDomain).ToArray())))
            .WithLedgerContract<CategoryResponse[]>("ListCategories");
        categories.MapGet("/{categoryId:guid}", (Guid categoryId, ICurrentUser currentUser, CategoryService service,
            CancellationToken cancellationToken) => LedgerEndpointResults.ExecuteAsync(async () =>
                Results.Ok(CategoryResponse.FromDomain(await service.GetAsync(currentUser.RequireIdentity(), categoryId, cancellationToken)))))
            .WithLedgerContract<CategoryResponse>("GetCategory");
        categories.MapPost("", (CreateCategoryRequest request, ICurrentUser currentUser, CategoryService service,
            CancellationToken cancellationToken) => LedgerEndpointResults.ExecuteAsync(async () =>
            {
                var category = await service.CreateAsync(currentUser.RequireIdentity(),
                    new(request.Name, request.TransactionType, request.Icon, request.ColorToken), cancellationToken);
                return Results.Created($"/api/categories/{category.Id:D}", CategoryResponse.FromDomain(category));
            }))
            .WithLedgerContract<CategoryResponse>("CreateCategory", StatusCodes.Status201Created);
        categories.MapPatch("/{categoryId:guid}", (Guid categoryId, UpdateCategoryRequest request, ICurrentUser currentUser,
            CategoryService service, CancellationToken cancellationToken) => LedgerEndpointResults.ExecuteAsync(async () =>
                Results.Ok(CategoryResponse.FromDomain(await service.UpdateAsync(currentUser.RequireIdentity(), categoryId,
                    new(request.Name, request.TransactionType, request.Version, request.Icon, request.ColorToken), cancellationToken)))))
            .WithLedgerContract<CategoryResponse>("UpdateCategory");
        categories.MapDelete("/{categoryId:guid}", (Guid categoryId, long version, ICurrentUser currentUser, CategoryService service,
            CancellationToken cancellationToken) => LedgerEndpointResults.ExecuteAsync(async () =>
                Results.Ok(CategoryResponse.FromDomain(await service.ArchiveAsync(currentUser.RequireIdentity(), categoryId, version, cancellationToken)))))
            .WithLedgerContract<CategoryResponse>("ArchiveCategory");
        return endpoints;
    }
}
