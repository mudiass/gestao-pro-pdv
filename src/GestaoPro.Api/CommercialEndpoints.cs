using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GestaoPro.Application.Abstractions;
using GestaoPro.Application.Services;
using GestaoPro.Contracts.Dashboard;
using GestaoPro.Core.Entities;
using Microsoft.AspNetCore.Antiforgery;

namespace GestaoPro.Api;

internal static class CommercialEndpoints
{
    private const int MaximumPageSize = 100;

    public static void MapCommercialEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/customers", (
            ClaimsPrincipal user,
            IStoreDataStore dataStore,
            IAccountStore accountStore,
            string? q = null,
            int page = 1,
            int pageSize = 50,
            bool includeInactive = false) =>
        {
            if (!StoreDataEndpoints.TryGetPaging(page, pageSize, out var skip) ||
                q?.Length > 120)
            {
                return Results.Problem(
                    title: "Filtro ou paginação inválidos",
                    statusCode: StatusCodes.Status400BadRequest);
            }
            if (includeInactive && !user.IsInRole("Administrador"))
            {
                return Results.Forbid();
            }
            if (StoreDataEndpoints.TryCreateOperationsService(user, dataStore, accountStore, out var operations) is not null)
            {
                return Results.Problem(statusCode: StatusCodes.Status401Unauthorized);
            }

            var query = operations!.Customers.AsEnumerable();
            if (!includeInactive)
            {
                query = query.Where(customer => customer.IsActive);
            }
            if (!string.IsNullOrWhiteSpace(q))
            {
                var term = q.Trim();
                query = query.Where(customer =>
                    customer.Name.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    customer.Phone.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    customer.Document.Contains(term, StringComparison.OrdinalIgnoreCase));
            }
            var customers = query.OrderBy(customer => customer.Name).ToArray();
            return Results.Ok(new
            {
                page,
                pageSize,
                totalCount = customers.Length,
                items = customers.Skip(skip).Take(pageSize).Select(ToCustomerResponse)
            });
        }).WithSummary("Lista clientes").WithDescription("Pesquisa e pagina os clientes da loja autenticada.");

        api.MapGet("/customers/{customerId:guid}", (
            Guid customerId,
            ClaimsPrincipal user,
            IStoreDataStore dataStore,
            IAccountStore accountStore) =>
        {
            if (StoreDataEndpoints.TryCreateOperationsService(user, dataStore, accountStore, out var operations) is not null)
            {
                return Results.Problem(statusCode: StatusCodes.Status401Unauthorized);
            }
            var customer = operations!.Customers.SingleOrDefault(item => item.Id == customerId);
            if (customer is null || (!customer.IsActive && !user.IsInRole("Administrador")))
            {
                return Results.NotFound();
            }
            return Results.Ok(ToCustomerResponse(customer));
        }).WithSummary("Obtém um cliente");

        api.MapGet("/customers/{customerId:guid}/sales", (
            Guid customerId,
            ClaimsPrincipal user,
            IStoreDataStore dataStore,
            IAccountStore accountStore,
            int page = 1,
            int pageSize = 50) =>
        {
            if (!StoreDataEndpoints.TryGetPaging(page, pageSize, out var skip))
            {
                return Results.Problem(title: "Paginação inválida", statusCode: StatusCodes.Status400BadRequest);
            }
            if (StoreDataEndpoints.TryCreateOperationsService(user, dataStore, accountStore, out var operations) is not null)
            {
                return Results.Problem(statusCode: StatusCodes.Status401Unauthorized);
            }
            if (operations!.Customers.All(item => item.Id != customerId))
            {
                return Results.NotFound();
            }
            var sales = operations.Sales
                .Where(item => item.CustomerId == customerId)
                .Where(item => user.IsInRole("Administrador") || item.OperatorName == operations.OperatorName)
                .OrderByDescending(item => item.CreatedAt)
                .ToArray();
            return Results.Ok(new
            {
                page,
                pageSize,
                totalCount = sales.Length,
                items = sales.Skip(skip).Take(pageSize).Select(ToSaleResponse)
            });
        }).WithSummary("Lista o histórico de compras de um cliente");

        api.MapPost("/customers", async (
            CustomerRequest? request,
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
            if (request is null || !IsValidCustomerRequest(request))
            {
                return StoreDataEndpoints.InvalidRequest();
            }
            if (StoreDataEndpoints.TryCreateOperationsService(user, dataStore, accountStore, out var operations) is not null)
            {
                return Results.Problem(statusCode: StatusCodes.Status401Unauthorized);
            }

            var result = operations!.AddCustomer(
                request.Name,
                request.Phone ?? string.Empty,
                request.Email ?? string.Empty,
                request.Document ?? string.Empty);
            if (!result.Succeeded)
            {
                return StoreDataEndpoints.InvalidOperation(result.Message);
            }
            var customer = operations.Customers.Single(item => item.Id == result.EntityId);
            return Results.Created($"/api/v1/customers/{customer.Id}", ToCustomerResponse(customer));
        }).WithSummary("Cadastra um cliente");

        api.MapPut("/customers/{customerId:guid}", async (
            Guid customerId,
            CustomerRequest? request,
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
            if (request is null || !IsValidCustomerRequest(request))
            {
                return StoreDataEndpoints.InvalidRequest();
            }
            if (StoreDataEndpoints.TryCreateOperationsService(user, dataStore, accountStore, out var operations) is not null)
            {
                return Results.Problem(statusCode: StatusCodes.Status401Unauthorized);
            }
            var current = operations!.Customers.SingleOrDefault(item => item.Id == customerId);
            if (current is null)
            {
                return Results.NotFound();
            }
            var result = operations.UpdateCustomer(new Customer
            {
                Id = customerId,
                Name = request.Name,
                Phone = request.Phone ?? string.Empty,
                Email = request.Email ?? string.Empty,
                Document = request.Document ?? string.Empty,
                IsActive = current.IsActive,
                CreatedAt = current.CreatedAt
            });
            return result.Succeeded
                ? Results.Ok(ToCustomerResponse(operations.Customers.Single(item => item.Id == customerId)))
                : StoreDataEndpoints.InvalidOperation(result.Message);
        }).RequireAuthorization("Administrators").WithSummary("Atualiza um cliente");

        api.MapPatch("/customers/{customerId:guid}/active", async (
            Guid customerId,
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
                return StoreDataEndpoints.InvalidRequest();
            }
            if (StoreDataEndpoints.TryCreateOperationsService(user, dataStore, accountStore, out var operations) is not null)
            {
                return Results.Problem(statusCode: StatusCodes.Status401Unauthorized);
            }
            var result = operations!.SetCustomerActive(customerId, request.IsActive);
            return result.Succeeded
                ? Results.NoContent()
                : operations.Customers.All(item => item.Id != customerId)
                    ? Results.NotFound()
                    : StoreDataEndpoints.InvalidOperation(result.Message);
        }).RequireAuthorization("Administrators").WithSummary("Ativa ou inativa um cliente");

        api.MapGet("/cash/sessions/current", (
            ClaimsPrincipal user,
            IStoreDataStore dataStore,
            IAccountStore accountStore) =>
        {
            if (StoreDataEndpoints.TryCreateOperationsService(user, dataStore, accountStore, out var operations) is not null)
            {
                return Results.Problem(statusCode: StatusCodes.Status401Unauthorized);
            }
            var session = dataStore.LoadOpenCashSession();
            return session is null
                ? Results.NotFound()
                : Results.Ok(ToCashSessionResponse(session, operations!.ExpectedCash));
        }).WithSummary("Consulta o caixa aberto");

        api.MapGet("/cash/sessions", (
            ClaimsPrincipal user,
            IStoreDataStore dataStore,
            IAccountStore accountStore,
            int page = 1,
            int pageSize = 50) =>
        {
            if (!StoreDataEndpoints.TryGetPaging(page, pageSize, out var skip))
            {
                return Results.Problem(title: "Paginação inválida", statusCode: StatusCodes.Status400BadRequest);
            }
            if (StoreDataEndpoints.TryCreateOperationsService(user, dataStore, accountStore, out var operations) is not null)
            {
                return Results.Problem(statusCode: StatusCodes.Status401Unauthorized);
            }
            var sessions = operations!.CashSessions
                .Where(item => user.IsInRole("Administrador") || item.OperatorName == operations.OperatorName)
                .OrderByDescending(item => item.OpenedAt)
                .ToArray();
            return Results.Ok(new
            {
                page,
                pageSize,
                totalCount = sessions.Length,
                items = sessions.Skip(skip).Take(pageSize).Select(item => ToCashSessionResponse(item))
            });
        }).WithSummary("Lista sessões de caixa");

        api.MapGet("/cash/sessions/{sessionId:guid}/movements", (
            Guid sessionId,
            ClaimsPrincipal user,
            IStoreDataStore dataStore,
            IAccountStore accountStore,
            int page = 1,
            int pageSize = 50) =>
        {
            if (!StoreDataEndpoints.TryGetPaging(page, pageSize, out var skip))
            {
                return Results.Problem(title: "Paginação inválida", statusCode: StatusCodes.Status400BadRequest);
            }
            if (StoreDataEndpoints.TryCreateOperationsService(user, dataStore, accountStore, out var operations) is not null)
            {
                return Results.Problem(statusCode: StatusCodes.Status401Unauthorized);
            }
            var session = operations!.CashSessions.SingleOrDefault(item => item.Id == sessionId);
            if (session is null || (!user.IsInRole("Administrador") && session.OperatorName != operations.OperatorName))
            {
                return Results.NotFound();
            }
            var movements = operations.CashMovements
                .Where(item => item.CashSessionId == sessionId)
                .OrderByDescending(item => item.CreatedAt)
                .ToArray();
            return Results.Ok(new
            {
                page,
                pageSize,
                totalCount = movements.Length,
                items = movements.Skip(skip).Take(pageSize).Select(item =>
                    new CashMovementResponse(item.Id, item.Type, item.Amount, item.Reason, AsOffset(item.CreatedAt)))
            });
        }).WithSummary("Lista movimentações de uma sessão de caixa");

        api.MapPost("/cash/sessions", async (
            OpenCashRequest? request,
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
            if (request is null || request.OpeningAmount < 0)
            {
                return StoreDataEndpoints.InvalidRequest();
            }
            if (StoreDataEndpoints.TryCreateOperationsService(user, dataStore, accountStore, out var operations) is not null)
            {
                return Results.Problem(statusCode: StatusCodes.Status401Unauthorized);
            }
            OperationResult result;
            try
            {
                result = operations!.OpenCash(request.OpeningAmount);
            }
            catch (InvalidOperationException exception)
            {
                return ConcurrentOperationConflict(exception.Message);
            }
            if (!result.Succeeded)
            {
                return StoreDataEndpoints.InvalidOperation(result.Message);
            }
            var session = operations.CashSessions.Single(item => item.Id == result.EntityId);
            return Results.Created($"/api/v1/cash/sessions/{session.Id}", ToCashSessionResponse(session, operations.ExpectedCash));
        }).WithSummary("Abre uma sessão de caixa");

        api.MapPost("/cash/sessions/{sessionId:guid}/movements", async (
            Guid sessionId,
            CashMovementRequest? request,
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
            if (request is null || request.Amount <= 0 ||
                request.Type?.Length > 40 || request.Reason?.Length > 300)
            {
                return StoreDataEndpoints.InvalidRequest();
            }
            if (StoreDataEndpoints.TryCreateOperationsService(user, dataStore, accountStore, out var operations) is not null)
            {
                return Results.Problem(statusCode: StatusCodes.Status401Unauthorized);
            }
            if (!operations!.CashIsOpen || operations.CashSessions.All(item => item.Id != sessionId || !item.IsOpen))
            {
                return Results.NotFound();
            }
            OperationResult result;
            try
            {
                result = operations.AddCashMovement(
                    request.Type ?? string.Empty,
                    request.Amount,
                    request.Reason ?? string.Empty);
            }
            catch (InvalidOperationException exception)
            {
                return ConcurrentOperationConflict(exception.Message);
            }
            if (!result.Succeeded)
            {
                return StoreDataEndpoints.InvalidOperation(result.Message);
            }
            var movement = dataStore.LoadCashMovements().Single(item => item.Id == result.EntityId);
            return Results.Created(
                $"/api/v1/cash/sessions/{sessionId}/movements/{movement.Id}",
                new CashMovementResponse(movement.Id, movement.Type, movement.Amount, movement.Reason, AsOffset(movement.CreatedAt)));
        }).WithSummary("Registra suprimento ou sangria");

        api.MapPost("/cash/sessions/{sessionId:guid}/close", async (
            Guid sessionId,
            CloseCashRequest? request,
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
            if (request is null || request.CountedAmount < 0)
            {
                return StoreDataEndpoints.InvalidRequest();
            }
            if (StoreDataEndpoints.TryCreateOperationsService(user, dataStore, accountStore, out var operations) is not null)
            {
                return Results.Problem(statusCode: StatusCodes.Status401Unauthorized);
            }
            if (!operations!.CashIsOpen || operations.CashSessions.All(item => item.Id != sessionId || !item.IsOpen))
            {
                return Results.NotFound();
            }
            OperationResult result;
            try
            {
                result = operations.CloseCash(request.CountedAmount);
            }
            catch (InvalidOperationException exception)
            {
                return ConcurrentOperationConflict(exception.Message);
            }
            if (!result.Succeeded)
            {
                return StoreDataEndpoints.InvalidOperation(result.Message);
            }
            var closedSession = dataStore.LoadCashSessions().Single(item => item.Id == sessionId);
            return Results.Ok(ToCashSessionResponse(closedSession));
        }).WithSummary("Fecha uma sessão de caixa");

        api.MapGet("/sales", (
            ClaimsPrincipal user,
            IStoreDataStore dataStore,
            IAccountStore accountStore,
            DateTimeOffset? from = null,
            DateTimeOffset? to = null,
            int page = 1,
            int pageSize = 50) =>
        {
            if (!StoreDataEndpoints.TryGetPaging(page, pageSize, out var skip) ||
                from > to)
            {
                return Results.Problem(title: "Filtro ou paginação inválidos", statusCode: StatusCodes.Status400BadRequest);
            }
            if (StoreDataEndpoints.TryCreateOperationsService(user, dataStore, accountStore, out var operations) is not null)
            {
                return Results.Problem(statusCode: StatusCodes.Status401Unauthorized);
            }
            var sales = operations!.Sales
                .Where(item => user.IsInRole("Administrador") || item.OperatorName == operations.OperatorName)
                .Where(item => from is null || AsOffset(item.CreatedAt) >= from.Value)
                .Where(item => to is null || AsOffset(item.CreatedAt) <= to.Value)
                .OrderByDescending(item => item.CreatedAt)
                .ToArray();
            return Results.Ok(new
            {
                page,
                pageSize,
                totalCount = sales.Length,
                items = sales.Skip(skip).Take(pageSize).Select(ToSaleResponse)
            });
        }).WithSummary("Lista vendas no período");

        api.MapGet("/sales/{saleId:guid}", (
            Guid saleId,
            ClaimsPrincipal user,
            IStoreDataStore dataStore,
            IAccountStore accountStore) =>
        {
            if (StoreDataEndpoints.TryCreateOperationsService(user, dataStore, accountStore, out var operations) is not null)
            {
                return Results.Problem(statusCode: StatusCodes.Status401Unauthorized);
            }
            var sale = operations!.Sales.SingleOrDefault(item => item.Id == saleId);
            return sale is null || (!user.IsInRole("Administrador") && sale.OperatorName != operations.OperatorName)
                ? Results.NotFound()
                : Results.Ok(ToSaleResponse(sale));
        }).WithSummary("Obtém uma venda");

        api.MapPost("/sales", async (
            CreateSaleRequest? request,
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
            if (request is null || request.Items is null || request.Payments is null ||
                request.Items.Count is 0 or > 100 || request.Payments.Count is 0 or > 10)
            {
                return StoreDataEndpoints.InvalidRequest();
            }
            var idempotencyKey = context.Request.Headers["Idempotency-Key"].ToString().Trim();
            if (idempotencyKey.Length is 0 or > 100)
            {
                return Results.Problem(
                    title: "Chave de idempotência inválida",
                    detail: "Envie o header Idempotency-Key com um valor de 1 a 100 caracteres.",
                    statusCode: StatusCodes.Status400BadRequest);
            }
            var requestHash = CreateSaleRequestHash(request);
            var previous = dataStore.LoadSaleByIdempotencyKey(idempotencyKey);
            if (previous is not null)
            {
                if (!IsSameHash(previous.RequestHash, requestHash))
                {
                    return IdempotencyConflict();
                }
                context.Response.Headers["Idempotency-Replayed"] = "true";
                return Results.Ok(ToSaleResponse(previous.Sale));
            }
            if (StoreDataEndpoints.TryCreateOperationsService(user, dataStore, accountStore, out var operations) is not null)
            {
                return Results.Problem(statusCode: StatusCodes.Status401Unauthorized);
            }
            OperationResult result;
            try
            {
                result = operations!.CompleteSale(
                    request.Items.Select(item => new SaleLineRequest(item.ProductId, item.Quantity, item.Discount)).ToArray(),
                    request.Payments.Select(item => new PaymentRequest(item.Method ?? string.Empty, item.Amount, item.ReceivedAmount)).ToArray(),
                    request.Discount,
                    request.CustomerId,
                    idempotencyKey,
                    requestHash);
            }
            catch (IdempotencyConflictException)
            {
                return IdempotencyConflict();
            }
            catch (InvalidOperationException exception)
            {
                return Results.Problem(
                    title: "A venda não pôde ser concluída devido a uma alteração concorrente.",
                    detail: exception.Message,
                    statusCode: StatusCodes.Status409Conflict);
            }
            if (!result.Succeeded)
            {
                return StoreDataEndpoints.InvalidOperation(result.Message);
            }
            var saleFromRequest = operations!.Sales.SingleOrDefault(item => item.Id == result.EntityId);
            if (saleFromRequest is null)
            {
                var replayedSale = dataStore.LoadSaleByIdempotencyKey(idempotencyKey);
                if (replayedSale is null || !IsSameHash(replayedSale.RequestHash, requestHash))
                {
                    return Results.Problem(
                        title: "Venda não encontrada após processamento.",
                        statusCode: StatusCodes.Status500InternalServerError);
                }
                context.Response.Headers["Idempotency-Replayed"] = "true";
                return Results.Ok(ToSaleResponse(replayedSale.Sale));
            }
            var sale = saleFromRequest;
            return Results.Created($"/api/v1/sales/{sale.Id}", ToSaleResponse(sale));
        }).WithSummary("Conclui uma venda");

        api.MapPost("/sales/{saleNumber:int}/cancel", async (
            int saleNumber,
            CancelSaleRequest? request,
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
            if (request is null || string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Length > 500)
            {
                return StoreDataEndpoints.InvalidRequest();
            }
            if (StoreDataEndpoints.TryCreateOperationsService(user, dataStore, accountStore, out var operations) is not null)
            {
                return Results.Problem(statusCode: StatusCodes.Status401Unauthorized);
            }
            OperationResult result;
            try
            {
                result = operations!.CancelSale(saleNumber, request.Reason);
            }
            catch (InvalidOperationException exception)
            {
                return ConcurrentOperationConflict(exception.Message);
            }
            return result.Succeeded
                ? Results.Ok(ToSaleResponse(operations.Sales.Single(item => item.Number == saleNumber)))
                : StoreDataEndpoints.InvalidOperation(result.Message);
        }).RequireAuthorization("Administrators").WithSummary("Cancela uma venda");

        api.MapGet("/dashboard", (
            ClaimsPrincipal user,
            IStoreDataStore dataStore,
            IAccountStore accountStore,
            DashboardService dashboardService) =>
        {
            if (StoreDataEndpoints.TryCreateOperationsService(user, dataStore, accountStore, out var operations) is not null)
            {
                return Results.Problem(statusCode: StatusCodes.Status401Unauthorized);
            }
            var storeId = AuthenticationEndpoints.TryGetStoreId(user, out var id) ? id : Guid.Empty;
            var store = accountStore.LoadAll().FirstOrDefault(account => account.Store.Id == storeId)?.Store;
            var sales = operations!.Sales
                .Where(sale => user.IsInRole("Administrador") || sale.OperatorName == operations.OperatorName)
                .ToArray();
            var snapshot = dashboardService.GetDashboard(
                store?.StoreName ?? string.Empty,
                store?.BusinessType ?? string.Empty,
                operations.Products.ToArray(),
                sales);
            return Results.Ok(snapshot);
        }).WithSummary("Consulta indicadores do dashboard");

        api.MapGet("/reports/sales", (
            ClaimsPrincipal user,
            IStoreDataStore dataStore,
            IAccountStore accountStore,
            DateTimeOffset? from = null,
            DateTimeOffset? to = null,
            int page = 1,
            int pageSize = 50) =>
        {
            if (from > to || !StoreDataEndpoints.TryGetPaging(page, pageSize, out var skip))
            {
                return Results.Problem(title: "Período ou paginação inválidos", statusCode: StatusCodes.Status400BadRequest);
            }
            if (StoreDataEndpoints.TryCreateOperationsService(user, dataStore, accountStore, out var operations) is not null)
            {
                return Results.Problem(statusCode: StatusCodes.Status401Unauthorized);
            }
            var sales = operations!.Sales
                .Where(item => user.IsInRole("Administrador") || item.OperatorName == operations.OperatorName)
                .Where(item => item.Status == "Concluída")
                .Where(item => from is null || AsOffset(item.CreatedAt) >= from.Value)
                .Where(item => to is null || AsOffset(item.CreatedAt) <= to.Value)
                .ToArray();
            return Results.Ok(new SalesReportResponse(
                page,
                pageSize,
                sales.Length,
                sales.Length,
                sales.Sum(item => item.Total),
                sales.Length == 0 ? 0 : sales.Average(item => item.Total),
                sales.OrderByDescending(item => item.CreatedAt)
                    .Skip(skip)
                    .Take(pageSize)
                    .Select(ToSaleResponse)
                    .ToArray()));
        }).WithSummary("Gera relatório de vendas");

        api.MapGet("/reports/best-sellers", (
            ClaimsPrincipal user,
            IStoreDataStore dataStore,
            IAccountStore accountStore,
            DateTimeOffset? from = null,
            DateTimeOffset? to = null,
            int take = 20) =>
        {
            if (from > to || take is < 1 or > 100)
            {
                return Results.Problem(title: "Período ou limite inválidos", statusCode: StatusCodes.Status400BadRequest);
            }
            if (StoreDataEndpoints.TryCreateOperationsService(user, dataStore, accountStore, out var operations) is not null)
            {
                return Results.Problem(statusCode: StatusCodes.Status401Unauthorized);
            }
            var sales = FilterSales(operations!, user, from, to);
            var products = sales.Where(item => item.Status == "Concluída")
                .SelectMany(item => item.Items ?? [])
                .GroupBy(item => item.ProductName)
                .Select(group => new BestSellerResponse(
                    group.Key,
                    group.Sum(item => item.Quantity),
                    group.Sum(item => item.LineTotal)))
                .OrderByDescending(item => item.Quantity)
                .ThenBy(item => item.ProductName)
                .Take(take)
                .ToArray();
            return Results.Ok(products);
        }).RequireAuthorization("Administrators").WithSummary("Gera relatório de produtos mais vendidos");

        api.MapGet("/reports/stock", (
            IStoreDataStore dataStore,
            int page = 1,
            int pageSize = 50) =>
        {
            if (!StoreDataEndpoints.TryGetPaging(page, pageSize, out var skip))
            {
                return Results.Problem(title: "Paginação inválida", statusCode: StatusCodes.Status400BadRequest);
            }
            var products = dataStore.LoadProducts().OrderBy(item => item.Name).ToArray();
            var categories = dataStore.LoadCategories().ToDictionary(item => item.Id, item => item.Name);
            return Results.Ok(new
            {
                page,
                pageSize,
                totalCount = products.Length,
                items = products.Skip(skip).Take(pageSize).Select(item => new StockReportItemResponse(
                    item.Id,
                    item.Sku,
                    item.Name,
                    item.CategoryId is Guid categoryId && categories.TryGetValue(categoryId, out var categoryName)
                        ? categoryName
                        : string.Empty,
                    item.StockQuantity,
                    item.MinimumStock,
                    item.StockQuantity <= item.MinimumStock))
            });
        }).RequireAuthorization("Administrators").WithSummary("Gera relatório de posição do estoque");

        api.MapGet("/reports/cash-sessions", (
            ClaimsPrincipal user,
            IStoreDataStore dataStore,
            IAccountStore accountStore,
            DateTimeOffset? from = null,
            DateTimeOffset? to = null) =>
        {
            if (from > to)
            {
                return Results.Problem(title: "Período inválido", statusCode: StatusCodes.Status400BadRequest);
            }
            if (StoreDataEndpoints.TryCreateOperationsService(user, dataStore, accountStore, out var operations) is not null)
            {
                return Results.Problem(statusCode: StatusCodes.Status401Unauthorized);
            }
            var sessions = operations!.CashSessions
                .Where(item => user.IsInRole("Administrador") || item.OperatorName == operations.OperatorName)
                .Where(item => from is null || AsOffset(item.OpenedAt) >= from.Value)
                .Where(item => to is null || AsOffset(item.OpenedAt) <= to.Value)
                .OrderByDescending(item => item.OpenedAt)
                .Select(item => ToCashSessionResponse(item))
                .ToArray();
            return Results.Ok(sessions);
        }).WithSummary("Gera relatório de fechamentos de caixa");

        api.MapGet("/audit", (
            ClaimsPrincipal user,
            IStoreDataStore dataStore,
            int page = 1,
            int pageSize = 50) =>
        {
            if (!StoreDataEndpoints.TryGetPaging(page, pageSize, out var skip))
            {
                return Results.Problem(title: "Paginação inválida", statusCode: StatusCodes.Status400BadRequest);
            }
            var entries = dataStore.LoadAuditLogs().OrderByDescending(item => item.CreatedAt).ToArray();
            return Results.Ok(new
            {
                page,
                pageSize,
                totalCount = entries.Length,
                items = entries.Skip(skip).Take(pageSize).Select(item => new AuditResponse(
                    item.Id,
                    item.OperatorName,
                    item.Action,
                    item.EntityName,
                    item.EntityId,
                    item.Details,
                    AsOffset(item.CreatedAt)))
            });
        }).RequireAuthorization("Administrators").WithSummary("Consulta trilha de auditoria");
    }

    private static bool IsValidCustomerRequest(CustomerRequest request) =>
        !string.IsNullOrWhiteSpace(request.Name) &&
        request.Name.Length <= 200 &&
        (request.Phone?.Length ?? 0) <= 40 &&
        (request.Email?.Length ?? 0) <= 254 &&
        (request.Document?.Length ?? 0) <= 40;

    private static CustomerResponse ToCustomerResponse(Customer customer) => new(
        customer.Id,
        customer.Name,
        customer.Phone,
        customer.Email,
        customer.Document,
        customer.IsActive,
        AsOffset(customer.CreatedAt));

    private static CashSessionResponse ToCashSessionResponse(CashSession session, decimal? currentExpected = null) => new(
        session.Id,
        session.OperatorName,
        session.OpeningAmount,
        session.IsOpen ? currentExpected ?? session.ExpectedAmount : session.ExpectedAmount,
        session.CountedAmount,
        session.Difference,
        session.IsOpen,
        AsOffset(session.OpenedAt),
        session.ClosedAt is null ? null : AsOffset(session.ClosedAt.Value));

    private static SaleResponse ToSaleResponse(SaleRecord sale) => new(
        sale.Id,
        sale.CashSessionId,
        sale.Number,
        sale.Status,
        sale.OperatorName,
        sale.CustomerId,
        sale.Subtotal,
        sale.Discount,
        sale.Total,
        sale.PaymentMethod,
        sale.AmountReceived,
        AsOffset(sale.CreatedAt),
        sale.Items?.Select(item => new SaleItemResponse(
            item.ProductId, item.ProductName, item.Quantity, item.UnitPrice, item.Discount, item.LineTotal)).ToArray() ?? [],
        sale.Payments?.Select(item => new PaymentResponse(
            item.Method, item.Amount, item.ReceivedAmount, item.ChangeAmount)).ToArray() ?? []);

    private static SaleResponse ToSaleResponse(StoredSale sale) => new(
        sale.Id,
        sale.CashSessionId,
        sale.Number,
        sale.Status,
        sale.OperatorName,
        sale.CustomerId,
        sale.Subtotal,
        sale.Discount,
        sale.Total,
        sale.PaymentMethod,
        sale.AmountReceived,
        AsOffset(sale.CreatedAt),
        sale.Items.Select(item => new SaleItemResponse(
            item.ProductId, item.ProductName, item.Quantity, item.UnitPrice, item.Discount, item.LineTotal)).ToArray(),
        sale.Payments.Select(item => new PaymentResponse(
            item.Method, item.Amount, item.ReceivedAmount, item.ChangeAmount)).ToArray());

    private static IReadOnlyList<SaleRecord> FilterSales(
        StoreOperationsService operations,
        ClaimsPrincipal user,
        DateTimeOffset? from,
        DateTimeOffset? to) =>
        operations.Sales
            .Where(item => user.IsInRole("Administrador") || item.OperatorName == operations.OperatorName)
            .Where(item => from is null || AsOffset(item.CreatedAt) >= from.Value)
            .Where(item => to is null || AsOffset(item.CreatedAt) <= to.Value)
            .ToArray();

    private static DateTimeOffset AsOffset(DateTime value) =>
        value.Kind switch
        {
            DateTimeKind.Utc => new DateTimeOffset(value),
            DateTimeKind.Local => new DateTimeOffset(value),
            _ => new DateTimeOffset(DateTime.SpecifyKind(value, DateTimeKind.Local))
        };

    private static string CreateSaleRequestHash(CreateSaleRequest request)
    {
        var canonicalRequest = new
        {
            items = request.Items!
                .OrderBy(item => item.ProductId)
                .ThenBy(item => item.Quantity)
                .ThenBy(item => item.Discount)
                .Select(item => new { item.ProductId, item.Quantity, item.Discount }),
            payments = request.Payments!
                .OrderBy(item => item.Method, StringComparer.Ordinal)
                .ThenBy(item => item.Amount)
                .ThenBy(item => item.ReceivedAmount)
                .Select(item => new { item.Method, item.Amount, item.ReceivedAmount }),
            request.Discount,
            request.CustomerId
        };
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(canonicalRequest)));
    }

    private static bool IsSameHash(string storedHash, string requestHash) =>
        CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(storedHash),
            Encoding.UTF8.GetBytes(requestHash));

    private static IResult IdempotencyConflict() => Results.Problem(
        title: "Chave de idempotência já utilizada",
        detail: "Use uma nova chave para enviar uma venda diferente.",
        statusCode: StatusCodes.Status409Conflict);

    private static IResult ConcurrentOperationConflict(string detail) => Results.Problem(
        title: "A operação não pode ser concluída porque os dados mudaram.",
        detail: detail,
        statusCode: StatusCodes.Status409Conflict);

    /// <summary>Dados de criação e atualização de um cliente.</summary>
    public sealed record CustomerRequest(string Name, string? Phone, string? Email, string? Document);

    /// <summary>Cliente disponível na loja autenticada.</summary>
    public sealed record CustomerResponse(
        Guid Id, string Name, string Phone, string Email, string Document, bool IsActive, DateTimeOffset CreatedAt);

    /// <summary>Alterna o estado ativo de um recurso.</summary>
    public sealed record SetActiveRequest(bool IsActive);

    /// <summary>Valores iniciais para abertura do caixa.</summary>
    public sealed record OpenCashRequest(decimal OpeningAmount);

    /// <summary>Dados de fechamento do caixa.</summary>
    public sealed record CloseCashRequest(decimal CountedAmount);

    /// <summary>Movimentação manual de suprimento ou sangria.</summary>
    public sealed record CashMovementRequest(string? Type, decimal Amount, string? Reason);

    /// <summary>Resumo de uma sessão de caixa.</summary>
    public sealed record CashSessionResponse(
        Guid Id,
        string OperatorName,
        decimal OpeningAmount,
        decimal ExpectedAmount,
        decimal? CountedAmount,
        decimal? Difference,
        bool IsOpen,
        DateTimeOffset OpenedAt,
        DateTimeOffset? ClosedAt);

    /// <summary>Movimentação de caixa registrada.</summary>
    public sealed record CashMovementResponse(
        Guid Id, string Type, decimal Amount, string Reason, DateTimeOffset CreatedAt);

    /// <summary>Item enviado para conclusão de uma venda.</summary>
    public sealed record CreateSaleItemRequest(Guid ProductId, int Quantity, decimal Discount);

    /// <summary>Pagamento alocado para uma venda.</summary>
    public sealed record CreatePaymentRequest(string? Method, decimal Amount, decimal ReceivedAmount);

    /// <summary>Dados para concluir uma venda.</summary>
    public sealed record CreateSaleRequest(
        IReadOnlyList<CreateSaleItemRequest>? Items,
        IReadOnlyList<CreatePaymentRequest>? Payments,
        decimal Discount,
        Guid? CustomerId);

    /// <summary>Motivo obrigatório para cancelar uma venda.</summary>
    public sealed record CancelSaleRequest(string? Reason);

    /// <summary>Item pertencente a uma venda.</summary>
    public sealed record SaleItemResponse(
        Guid ProductId, string ProductName, int Quantity, decimal UnitPrice, decimal Discount, decimal LineTotal);

    /// <summary>Pagamento de uma venda.</summary>
    public sealed record PaymentResponse(string Method, decimal Amount, decimal ReceivedAmount, decimal ChangeAmount);

    /// <summary>Venda registrada pela loja.</summary>
    public sealed record SaleResponse(
        Guid Id,
        Guid CashSessionId,
        int Number,
        string Status,
        string OperatorName,
        Guid? CustomerId,
        decimal Subtotal,
        decimal Discount,
        decimal Total,
        string PaymentMethod,
        decimal AmountReceived,
        DateTimeOffset CreatedAt,
        IReadOnlyList<SaleItemResponse> Items,
        IReadOnlyList<PaymentResponse> Payments);

    /// <summary>Agregados e vendas correspondentes ao período solicitado.</summary>
    public sealed record SalesReportResponse(
        int Page,
        int PageSize,
        int TotalCount,
        int SaleCount,
        decimal Total,
        decimal AverageTicket,
        IReadOnlyList<SaleResponse> Items);

    /// <summary>Totais de quantidade e receita por produto vendido.</summary>
    public sealed record BestSellerResponse(string ProductName, int Quantity, decimal Total);

    /// <summary>Posição atual de um produto no estoque.</summary>
    public sealed record StockReportItemResponse(
        Guid ProductId,
        string Sku,
        string Name,
        string CategoryName,
        int StockQuantity,
        int MinimumStock,
        bool IsBelowMinimum);

    /// <summary>Registro da trilha de auditoria.</summary>
    public sealed record AuditResponse(
        Guid Id,
        string OperatorName,
        string Action,
        string EntityName,
        string EntityId,
        string Details,
        DateTimeOffset CreatedAt);
}
