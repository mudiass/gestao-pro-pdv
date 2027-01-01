using System.Security.Claims;
using GestaoPro.Application.Abstractions;
using GestaoPro.Application.Services;
using GestaoPro.Core.Entities;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;

namespace GestaoPro.Api;

public static class StoreDataEndpoints
{
    private const int MaximumPageSize = 100;

    public static void MapStoreDataEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/v1").RequireAuthorization();
        api.AddEndpointFilter(async (context, next) =>
        {
            var user = context.HttpContext.User;
            if (!Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) ||
                !AuthenticationEndpoints.TryGetStoreId(user, out var storeId))
            {
                return Results.Problem(statusCode: StatusCodes.Status401Unauthorized);
            }

            var accounts = context.HttpContext.RequestServices
                .GetRequiredService<IAccountStore>()
                .LoadAll();
            var account = accounts.SingleOrDefault(item => item.Id == userId && item.IsActive);
            if (account is null ||
                account.Store.Id != storeId ||
                !string.Equals(account.Role, user.FindFirstValue(ClaimTypes.Role), StringComparison.Ordinal))
            {
                return Results.Problem(statusCode: StatusCodes.Status401Unauthorized);
            }
            if (accounts.Any(item => item.Store.Id != storeId))
            {
                context.HttpContext.RequestServices
                    .GetRequiredService<ILoggerFactory>()
                    .CreateLogger(nameof(StoreDataEndpoints))
                    .LogCritical("Commercial API request rejected because its PostgreSQL database contains multiple store scopes.");
                return Results.Problem(
                    title: "Escopo de loja incompatível",
                    detail: "A API comercial requer um banco PostgreSQL isolado por loja.",
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            }

            return await next(context);
        });

        api.MapPut("/store/profile", async (
            UpdateStoreProfileRequest? request,
            HttpContext context,
            IAntiforgery antiforgery,
            ClaimsPrincipal user,
            IAccountStore accountStore) =>
        {
            var csrfProblem = await AuthenticationEndpoints.ValidateCsrfAsync(context, antiforgery);
            if (csrfProblem is not null)
            {
                return csrfProblem;
            }
            if (request is null)
            {
                return InvalidRequest();
            }
            if (!AuthenticationEndpoints.TryGetStoreId(user, out var storeId))
            {
                return Results.Problem(statusCode: StatusCodes.Status401Unauthorized);
            }
            var account = accountStore.LoadAll().SingleOrDefault(item => item.Store.Id == storeId);
            if (account is null)
            {
                return Results.NotFound();
            }
            var profile = account.Store;
            profile.StoreName = request.StoreName?.Trim() ?? string.Empty;
            profile.BusinessType = request.BusinessType?.Trim() ?? string.Empty;
            profile.Document = request.Document?.Trim() ?? string.Empty;
            profile.Phone = request.Phone?.Trim() ?? string.Empty;
            profile.Address = request.Address?.Trim() ?? string.Empty;
            profile.MaximumDiscountPercent = request.MaximumDiscountPercent;
            accountStore.SaveStoreProfile(profile);
            return Results.Ok(profile);
        }).RequireAuthorization("Administrators");

        api.MapGet("/products", (
            ClaimsPrincipal user,
            IStoreDataStore dataStore,
            string? q = null,
            int page = 1,
            int pageSize = 50,
            bool includeInactive = false) =>
        {
            if (!TryGetPaging(page, pageSize, out var skip))
            {
                return Results.Problem(
                    title: "Paginação inválida",
                    detail: $"page deve ser positivo e pageSize deve estar entre 1 e {MaximumPageSize}.",
                    statusCode: StatusCodes.Status400BadRequest);
            }
            if (q?.Length > 120)
            {
                return Results.Problem(
                    title: "Filtro inválido",
                    detail: "O filtro de pesquisa pode ter no máximo 120 caracteres.",
                    statusCode: StatusCodes.Status400BadRequest);
            }
            if (includeInactive && !user.IsInRole("Administrador"))
            {
                return Results.Forbid();
            }

            var pageOfProducts = dataStore.SearchProducts(q, includeInactive, skip, pageSize);
            var isAdministrator = user.IsInRole("Administrador");
            return Results.Ok(new
            {
                page,
                pageSize,
                pageOfProducts.TotalCount,
                items = pageOfProducts.Items.Select(product => ToProductResponse(product, isAdministrator))
            });
        });

        api.MapGet("/products/{productId:guid}", (
            Guid productId,
            ClaimsPrincipal user,
            IStoreDataStore dataStore,
            bool includeInactive = false) =>
        {
            if (includeInactive && !user.IsInRole("Administrador"))
            {
                return Results.Forbid();
            }

            var product = dataStore.LoadProduct(productId);
            if (product is null || (!includeInactive && !product.IsActive))
            {
                return Results.NotFound();
            }
            return Results.Ok(ToProductResponse(product, user.IsInRole("Administrador")));
        });

        api.MapPost("/categories", async (
            CreateCategoryRequest? request,
            HttpContext context,
            IAntiforgery antiforgery,
            ClaimsPrincipal user,
            IStoreDataStore dataStore,
            IAccountStore accountStore) =>
        {
            var csrfProblem = await AuthenticationEndpoints.ValidateCsrfAsync(context, antiforgery);
            if (csrfProblem is not null)
            {
                return csrfProblem;
            }
            if (request is null)
            {
                return InvalidRequest();
            }
            var contextError = TryCreateOperationsService(user, dataStore, accountStore, out var operations);
            if (contextError is not null)
            {
                return contextError;
            }

            var result = operations!.AddCategory(request.Name ?? string.Empty);
            return result.Succeeded
                ? Results.Created($"/api/v1/categories/{result.EntityId:D}", new { id = result.EntityId, request.Name })
                : InvalidOperation(result.Message);
        }).RequireAuthorization("Administrators");

        api.MapGet("/categories", (IStoreDataStore dataStore) =>
            Results.Ok(dataStore.LoadCategories()));

        api.MapPost("/products", async (
            CreateProductRequest? request,
            HttpContext context,
            IAntiforgery antiforgery,
            ClaimsPrincipal user,
            IStoreDataStore dataStore,
            IAccountStore accountStore) =>
        {
            var csrfProblem = await AuthenticationEndpoints.ValidateCsrfAsync(context, antiforgery);
            if (csrfProblem is not null)
            {
                return csrfProblem;
            }
            if (request is null)
            {
                return InvalidRequest();
            }
            var contextError = TryCreateOperationsService(user, dataStore, accountStore, out var operations);
            if (contextError is not null)
            {
                return contextError;
            }

            var result = operations!.AddProduct(
                request.Name ?? string.Empty,
                request.Sku ?? string.Empty,
                request.Barcode,
                request.CostPrice,
                request.SalePrice,
                request.InitialStock,
                request.MinimumStock,
                request.Description ?? string.Empty,
                request.CategoryId);
            if (!result.Succeeded)
            {
                return InvalidOperation(result.Message);
            }
            var product = dataStore.LoadProduct(result.EntityId!.Value);
            return Results.Created(
                $"/api/v1/products/{result.EntityId:D}",
                ToProductResponse(product!, includeCostPrice: true));
        }).RequireAuthorization("Administrators");

        api.MapPut("/products/{productId:guid}", async (
            Guid productId,
            UpdateProductRequest? request,
            HttpContext context,
            IAntiforgery antiforgery,
            ClaimsPrincipal user,
            IStoreDataStore dataStore,
            IAccountStore accountStore) =>
        {
            var csrfProblem = await AuthenticationEndpoints.ValidateCsrfAsync(context, antiforgery);
            if (csrfProblem is not null)
            {
                return csrfProblem;
            }
            if (request is null)
            {
                return InvalidRequest();
            }
            if (dataStore.LoadProduct(productId) is null)
            {
                return Results.NotFound();
            }
            var contextError = TryCreateOperationsService(user, dataStore, accountStore, out var operations);
            if (contextError is not null)
            {
                return contextError;
            }

            var result = operations!.UpdateProduct(new Product
            {
                Id = productId,
                Name = request.Name ?? string.Empty,
                Sku = request.Sku ?? string.Empty,
                Barcode = request.Barcode,
                Description = request.Description ?? string.Empty,
                CategoryId = request.CategoryId,
                CostPrice = request.CostPrice,
                SalePrice = request.SalePrice,
                MinimumStock = request.MinimumStock
            });
            return result.Succeeded ? Results.NoContent() : InvalidOperation(result.Message);
        }).RequireAuthorization("Administrators");

        api.MapPatch("/products/{productId:guid}/active", async (
            Guid productId,
            SetActiveRequest? request,
            HttpContext context,
            IAntiforgery antiforgery,
            ClaimsPrincipal user,
            IStoreDataStore dataStore,
            IAccountStore accountStore) =>
        {
            var csrfProblem = await AuthenticationEndpoints.ValidateCsrfAsync(context, antiforgery);
            if (csrfProblem is not null)
            {
                return csrfProblem;
            }
            if (request is null)
            {
                return InvalidRequest();
            }
            if (dataStore.LoadProduct(productId) is null)
            {
                return Results.NotFound();
            }
            var contextError = TryCreateOperationsService(user, dataStore, accountStore, out var operations);
            if (contextError is not null)
            {
                return contextError;
            }

            var result = operations!.SetProductActive(productId, request.IsActive);
            return result.Succeeded ? Results.NoContent() : InvalidOperation(result.Message);
        }).RequireAuthorization("Administrators");

        api.MapPost("/inventory/products/{productId:guid}/adjustments", async (
            Guid productId,
            StockAdjustmentRequest? request,
            HttpContext context,
            IAntiforgery antiforgery,
            ClaimsPrincipal user,
            IStoreDataStore dataStore,
            IAccountStore accountStore) =>
        {
            var csrfProblem = await AuthenticationEndpoints.ValidateCsrfAsync(context, antiforgery);
            if (csrfProblem is not null)
            {
                return csrfProblem;
            }
            if (request is null)
            {
                return InvalidRequest();
            }
            if (dataStore.LoadProduct(productId) is null)
            {
                return Results.NotFound();
            }
            if (request.Reason?.Length > 300 || request.Observation?.Length > 500)
            {
                return Results.Problem(
                    title: "Dados da movimentação inválidos",
                    detail: "O motivo pode ter até 300 caracteres e a observação até 500.",
                    statusCode: StatusCodes.Status400BadRequest);
            }
            var contextError = TryCreateOperationsService(user, dataStore, accountStore, out var operations);
            if (contextError is not null)
            {
                return contextError;
            }

            OperationResult result;
            try
            {
                result = operations!.AdjustStock(
                    productId,
                    request.Quantity,
                    request.IsEntry,
                    request.Reason ?? string.Empty,
                    request.Observation ?? string.Empty);
            }
            catch (InvalidOperationException exception)
            {
                return Results.Problem(
                    title: "Estoque alterado por outra operação",
                    detail: exception.Message,
                    statusCode: StatusCodes.Status409Conflict);
            }
            if (!result.Succeeded)
            {
                return InvalidOperation(result.Message);
            }
            var product = dataStore.LoadProduct(productId)!;
            return Results.Ok(new
            {
                product.Id,
                product.StockQuantity,
                message = result.Message
            });
        }).RequireAuthorization("Administrators");

        api.MapGet("/inventory/products/{productId:guid}/movements", (
            Guid productId,
            IStoreDataStore dataStore,
            int page = 1,
            int pageSize = 50) =>
        {
            if (!TryGetPaging(page, pageSize, out var skip))
            {
                return Results.Problem(
                    title: "Paginação inválida",
                    detail: $"page deve ser positivo e pageSize deve estar entre 1 e {MaximumPageSize}.",
                    statusCode: StatusCodes.Status400BadRequest);
            }
            if (dataStore.LoadProduct(productId) is null)
            {
                return Results.NotFound();
            }

            var movements = dataStore.LoadStockMovements(productId, skip, pageSize);
            return Results.Ok(new
            {
                page,
                pageSize,
                movements.TotalCount,
                items = movements.Items
            });
        });

        api.MapCommercialEndpoints();
    }

    internal static IResult? TryCreateOperationsService(
        ClaimsPrincipal user,
        IStoreDataStore dataStore,
        IAccountStore accountStore,
        out StoreOperationsService? operations)
    {
        operations = null;
        if (!Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) ||
            !AuthenticationEndpoints.TryGetStoreId(user, out var storeId))
        {
            return Results.Problem(statusCode: StatusCodes.Status401Unauthorized);
        }

        var accounts = accountStore.LoadAll();
        var account = accounts.SingleOrDefault(item => item.Id == userId && item.IsActive);
        if (account is null || account.Store.Id != storeId)
        {
            return Results.Problem(statusCode: StatusCodes.Status401Unauthorized);
        }
        operations = new StoreOperationsService(
            dataStore,
            account.Name,
            account.Role,
            account.Store.MaximumDiscountPercent);
        return null;
    }

    private static ProductResponse ToProductResponse(Product product, bool includeCostPrice) => new(
        product.Id,
        product.Sku,
        product.Barcode,
        product.Name,
        product.Description,
        product.CategoryId,
        includeCostPrice ? product.CostPrice : null,
        product.SalePrice,
        product.StockQuantity,
        product.MinimumStock,
        product.IsActive,
        product.CreatedAt,
        product.UpdatedAt);

    internal static bool TryGetPaging(int page, int pageSize, out int skip)
    {
        var offset = ((long)page - 1) * pageSize;
        if (page < 1 || pageSize < 1 || pageSize > MaximumPageSize || offset > int.MaxValue)
        {
            skip = 0;
            return false;
        }
        skip = (int)offset;
        return true;
    }

    internal static IResult InvalidRequest() => Results.Problem(
        title: "Corpo da requisição inválido",
        statusCode: StatusCodes.Status400BadRequest);

    internal static IResult InvalidOperation(string message) => Results.Problem(
        title: "Operação não permitida",
        detail: message,
        statusCode: StatusCodes.Status400BadRequest);

    public sealed record ProductResponse(
        Guid Id,
        string Sku,
        string? Barcode,
        string Name,
        string Description,
        Guid? CategoryId,
        decimal? CostPrice,
        decimal SalePrice,
        int StockQuantity,
        int MinimumStock,
        bool IsActive,
        DateTime CreatedAt,
        DateTime UpdatedAt);

    public sealed record CreateCategoryRequest(string? Name);
    public sealed record CreateProductRequest(
        string? Name,
        string? Sku,
        string? Barcode,
        decimal CostPrice,
        decimal SalePrice,
        int InitialStock,
        int MinimumStock,
        string? Description,
        Guid? CategoryId);
    public sealed record UpdateProductRequest(
        string? Name,
        string? Sku,
        string? Barcode,
        decimal CostPrice,
        decimal SalePrice,
        int MinimumStock,
        string? Description,
        Guid? CategoryId);
    public sealed record SetActiveRequest(bool IsActive);
    public sealed record UpdateStoreProfileRequest(
        string? StoreName,
        string? BusinessType,
        string? Document,
        string? Phone,
        string? Address,
        decimal MaximumDiscountPercent);
    public sealed record StockAdjustmentRequest(
        int Quantity,
        bool IsEntry,
        string? Reason,
        string? Observation);
}
