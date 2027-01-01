using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.IO;
using System.Security.Cryptography;
using GestaoPro.Application.Abstractions;
using GestaoPro.Core.Entities;

namespace GestaoPro.Desktop;

public sealed class ApiStoreDataStore : IStoreDataStore
{
    private readonly ApiDesktopSession _session;
    private readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public ApiStoreDataStore(ApiDesktopSession session)
    {
        _session = session;
    }

    public IReadOnlyList<Category> LoadCategories()
        => Get<List<Category>>("/api/v1/categories") ?? [];

    public IReadOnlyList<Product> LoadProducts()
        => GetAllPages<ApiProduct>(page =>
                $"/api/v1/products?page={page}&pageSize=100&includeInactive=true")
            .Select(ToProduct)
            .ToArray();

    public Product? LoadProduct(Guid productId)
        => Get<Product>($"/api/v1/products/{productId}");

    public PagedResult<Product> SearchProducts(string? searchText, bool includeInactive, int skip, int take)
    {
        var page = (skip / Math.Max(1, take)) + 1;
        var result = GetPaged<ApiProduct>($"/api/v1/products?q={Uri.EscapeDataString(searchText ?? string.Empty)}&page={page}&pageSize={take}&includeInactive={includeInactive}");
        return new PagedResult<Product>(
            result.Items.Select(ToProduct).ToArray(),
            result.TotalCount);
    }

    public PagedResult<StockMovement> LoadStockMovements(Guid productId, int skip, int take)
    {
        var page = (skip / Math.Max(1, take)) + 1;
        var result = GetPaged<ApiStockMovement>($"/api/v1/inventory/products/{productId}/movements?page={page}&pageSize={take}");
        return new PagedResult<StockMovement>(
            result.Items.Select(ToStockMovement).ToArray(),
            result.TotalCount);
    }

    public IReadOnlyList<StoredSale> LoadSales()
        => GetAllPages<ApiSale>(page => $"/api/v1/sales?page={page}&pageSize=100")
            .Select(ToStoredSale)
            .ToArray();

    public StoredIdempotentSale? LoadSaleByIdempotencyKey(string idempotencyKey)
        => null;

    public IReadOnlyList<Customer> LoadCustomers()
        => GetAllPages<ApiCustomer>(page =>
                $"/api/v1/customers?page={page}&pageSize=100&includeInactive=true")
            .Select(ToCustomer)
            .ToArray();

    public IReadOnlyList<StockMovement> LoadStockMovements()
    {
        var products = GetAllPages<ApiProduct>(page =>
            $"/api/v1/products?page={page}&pageSize=100&includeInactive=true");
        return products
            .SelectMany(product => GetAllPages<ApiStockMovement>(page =>
                $"/api/v1/inventory/products/{product.Id}/movements?page={page}&pageSize=100"))
            .Select(ToStockMovement)
            .OrderByDescending(movement => movement.CreatedAt)
            .ToArray();
    }

    public IReadOnlyList<CashMovement> LoadCashMovements()
        => LoadCashSessions()
            .SelectMany(session => GetAllPages<ApiCashMovement>(page =>
                $"/api/v1/cash/sessions/{session.Id}/movements?page={page}&pageSize=100")
                .Select(item => ToCashMovement(item, session.Id)))
            .ToArray();

    public IReadOnlyList<CashSession> LoadCashSessions()
        => GetAllPages<ApiCashSession>(page => $"/api/v1/cash/sessions?page={page}&pageSize=100")
            .Select(ToCashSession)
            .ToArray();

    public IReadOnlyList<AuditLog> LoadAuditLogs()
        => GetAllPages<ApiAuditLog>(page => $"/api/v1/audit?page={page}&pageSize=100")
            .Select(ToAuditLog)
            .ToArray();

    public CashSession? LoadOpenCashSession()
    {
        var response = _session.Http.GetAsync("/api/v1/cash/sessions/current").GetAwaiter().GetResult();
        return response.StatusCode == System.Net.HttpStatusCode.NotFound
            ? null
            : response.IsSuccessStatusCode
                ? ToCashSession(response.Content.ReadFromJsonAsync<ApiCashSession>(_json).GetAwaiter().GetResult()!)
                : throw ApiException(response);
    }

    public decimal LoadExpectedCash(Guid cashSessionId)
    {
        var session = LoadOpenCashSession();
        if (session is null || session.Id != cashSessionId)
        {
            throw new InvalidOperationException("A sessão de caixa aberta mudou durante a atualização.");
        }
        return session.ExpectedAmount;
    }

    public void AddCategory(Category category, string operatorName)
        => EnsureSuccess(_session.Http.PostAsJsonAsync("/api/v1/categories", new { name = category.Name }, _json).GetAwaiter().GetResult());

    public void AddProduct(Product product, string operatorName)
        => EnsureSuccess(_session.Http.PostAsJsonAsync("/api/v1/products", new
        {
            name = product.Name,
            sku = product.Sku,
            barcode = product.Barcode,
            costPrice = product.CostPrice,
            salePrice = product.SalePrice,
            initialStock = product.StockQuantity,
            minimumStock = product.MinimumStock,
            description = product.Description,
            categoryId = product.CategoryId
        }, _json).GetAwaiter().GetResult());

    public void UpdateProduct(Product product, string operatorName)
        => EnsureSuccess(_session.Http.PutAsJsonAsync($"/api/v1/products/{product.Id}", new
        {
            name = product.Name,
            sku = product.Sku,
            barcode = product.Barcode,
            costPrice = product.CostPrice,
            salePrice = product.SalePrice,
            minimumStock = product.MinimumStock,
            description = product.Description,
            categoryId = product.CategoryId
        }, _json).GetAwaiter().GetResult());

    public void SetProductActive(Guid productId, bool isActive, string operatorName)
        => EnsureSuccess(_session.Http.PatchAsJsonAsync($"/api/v1/products/{productId}/active", new { isActive }, _json).GetAwaiter().GetResult());

    public void AdjustStock(Guid productId, StockMovement movement)
        => EnsureSuccess(_session.Http.PostAsJsonAsync($"/api/v1/inventory/products/{productId}/adjustments", new
        {
            quantity = movement.Quantity,
            isEntry = string.Equals(movement.Type, "Entrada", StringComparison.OrdinalIgnoreCase),
            reason = movement.Reason,
            observation = movement.Observation
        }, _json).GetAwaiter().GetResult());

    public void OpenCash(CashSession session)
    {
        var response = _session.Http.PostAsJsonAsync(
            "/api/v1/cash/sessions",
            new { openingAmount = session.OpeningAmount },
            _json).GetAwaiter().GetResult();
        EnsureSuccess(response);
        var opened = response.Content.ReadFromJsonAsync<ApiCashSession>(_json).GetAwaiter().GetResult()
            ?? throw new InvalidOperationException("A API não devolveu a sessão de caixa aberta.");
        session.Id = opened.Id;
        session.OperatorName = opened.OperatorName;
        session.OpeningAmount = opened.OpeningAmount;
        session.ExpectedAmount = opened.ExpectedAmount;
        session.CountedAmount = opened.CountedAmount;
        session.Difference = opened.Difference;
        session.IsOpen = opened.IsOpen;
        session.OpenedAt = opened.OpenedAt.UtcDateTime;
        session.ClosedAt = opened.ClosedAt?.UtcDateTime;
    }

    public void AddCashMovement(CashMovement movement)
    {
        var response = _session.Http.PostAsJsonAsync($"/api/v1/cash/sessions/{movement.CashSessionId}/movements", new
        {
            type = movement.Type,
            amount = movement.Amount,
            reason = movement.Reason
        }, _json).GetAwaiter().GetResult();
        EnsureSuccess(response);
        var created = response.Content.ReadFromJsonAsync<ApiCashMovement>(_json).GetAwaiter().GetResult()
            ?? throw new InvalidOperationException("A API não devolveu a movimentação de caixa criada.");
        movement.Id = created.Id;
        movement.Type = created.Type;
        movement.Amount = created.Amount;
        movement.Reason = created.Reason;
        movement.CreatedAt = created.CreatedAt.UtcDateTime;
    }

    public decimal CloseCash(CashSession session, decimal countedAmount)
    {
        var response = _session.Http.PostAsJsonAsync(
            $"/api/v1/cash/sessions/{session.Id}/close",
            new { countedAmount },
            _json).GetAwaiter().GetResult();
        EnsureSuccess(response);
        var closed = response.Content.ReadFromJsonAsync<ApiCashSession>(_json).GetAwaiter().GetResult()
            ?? throw new InvalidOperationException("A API não devolveu a sessão de caixa fechada.");
        return closed.ExpectedAmount;
    }

    public StoredSaleResult CompleteSale(
        CashSession session,
        IReadOnlyList<SaleItemWrite> items,
        IReadOnlyList<Payment> payments,
        decimal subtotal,
        decimal discount,
        decimal total,
        Guid? customerId,
        string operatorName,
        DateTime createdAt,
        string? idempotencyKey = null,
        string? idempotencyRequestHash = null)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            idempotencyKey = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        }
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/sales")
        {
            Content = JsonContent.Create(new
            {
                items = items.Select(item => new { productId = item.ProductId, quantity = item.Quantity, discount = item.Discount }),
                payments = payments.Select(item => new
                {
                    method = item.Method,
                    amount = item.Amount,
                    receivedAmount = item.ReceivedAmount
                }),
                discount,
                customerId
            }, options: _json)
        };
        request.Headers.Add("Idempotency-Key", idempotencyKey);
        var response = _session.Http.SendAsync(request).GetAwaiter().GetResult();
        EnsureSuccess(response);
        var sale = response.Content.ReadFromJsonAsync<ApiSale>(_json).GetAwaiter().GetResult()
            ?? throw new InvalidOperationException("A API não devolveu a venda criada.");
        return new StoredSaleResult(sale.Number, sale.Id);
    }

    public void CancelSale(Guid saleId, string reason, string operatorName, DateTime cancelledAt)
    {
        var sale = Get<ApiSale>($"/api/v1/sales/{saleId}")
            ?? throw new InvalidOperationException("Venda não encontrada.");
        EnsureSuccess(_session.Http.PostAsJsonAsync(
            $"/api/v1/sales/{sale.Number}/cancel",
            new { reason },
            _json).GetAwaiter().GetResult());
    }

    public void SaveCustomer(Customer customer, string operatorName)
    {
        var payload = new
        {
            name = customer.Name,
            phone = customer.Phone,
            email = customer.Email,
            document = customer.Document
        };
        var existing = Get<ApiCustomer>($"/api/v1/customers/{customer.Id}");
        var response = existing is null
            ? _session.Http.PostAsJsonAsync("/api/v1/customers", payload, _json).GetAwaiter().GetResult()
            : _session.Http.PutAsJsonAsync($"/api/v1/customers/{customer.Id}", payload, _json).GetAwaiter().GetResult();
        EnsureSuccess(response);
    }

    public void SetCustomerActive(Guid customerId, bool isActive, string operatorName)
        => EnsureSuccess(_session.Http.PatchAsJsonAsync(
            $"/api/v1/customers/{customerId}/active",
            new { isActive },
            _json).GetAwaiter().GetResult());

    public void WriteAuditLog(AuditLog entry)
        => throw new NotSupportedException("A auditoria é gravada pela API.");

    public void CreateBackup(string destinationPath)
    {
        var bytes = _session.CreatePostgresBackup();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destinationPath))!);
        File.WriteAllBytes(destinationPath, bytes);
    }

    public string RestoreBackup(string sourcePath)
        => _session.RestorePostgresBackup(sourcePath);

    private T? Get<T>(string path)
    {
        var response = _session.Http.GetAsync(path).GetAwaiter().GetResult();
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return default;
        }
        EnsureSuccess(response);
        return response.Content.ReadFromJsonAsync<T>(_json).GetAwaiter().GetResult();
    }

    private Paged<T> GetPaged<T>(string path)
    {
        var response = _session.Http.GetAsync(path).GetAwaiter().GetResult();
        EnsureSuccess(response);
        return response.Content.ReadFromJsonAsync<Paged<T>>(_json).GetAwaiter().GetResult()
            ?? new Paged<T>([], 0);
    }

    private IReadOnlyList<T> GetAllPages<T>(Func<int, string> pathForPage)
    {
        var items = new List<T>();
        for (var page = 1; ; page++)
        {
            var result = GetPaged<T>(pathForPage(page));
            items.AddRange(result.Items);
            if (result.Items.Count == 0 || items.Count >= result.TotalCount)
            {
                return items;
            }
        }
    }

    private static void EnsureSuccess(HttpResponseMessage response)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw ApiException(response);
        }
    }

    private static InvalidOperationException ApiException(HttpResponseMessage response)
    {
        var body = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.TryGetProperty("detail", out var detail))
            {
                return new InvalidOperationException(detail.GetString() ?? "A API rejeitou a operação.");
            }
        }
        catch (JsonException)
        {
        }
        return new InvalidOperationException($"A API respondeu com {(int)response.StatusCode}.");
    }

    private static Product ToProduct(ApiProduct item) => new()
    {
        Id = item.Id,
        Sku = item.Sku,
        Barcode = item.Barcode,
        Name = item.Name,
        Description = item.Description,
        CategoryId = item.CategoryId,
        CostPrice = item.CostPrice ?? 0m,
        SalePrice = item.SalePrice,
        StockQuantity = item.StockQuantity,
        MinimumStock = item.MinimumStock,
        IsActive = item.IsActive,
        CreatedAt = item.CreatedAt.UtcDateTime,
        UpdatedAt = item.UpdatedAt.UtcDateTime
    };

    private static Customer ToCustomer(ApiCustomer item) => new()
    {
        Id = item.Id,
        Name = item.Name,
        Phone = item.Phone,
        Email = item.Email,
        Document = item.Document,
        IsActive = item.IsActive,
        CreatedAt = item.CreatedAt.UtcDateTime
    };

    private static CashSession ToCashSession(ApiCashSession item) => new()
    {
        Id = item.Id,
        OperatorName = item.OperatorName,
        OpeningAmount = item.OpeningAmount,
        ExpectedAmount = item.ExpectedAmount,
        CountedAmount = item.CountedAmount,
        Difference = item.Difference,
        IsOpen = item.IsOpen,
        OpenedAt = item.OpenedAt.UtcDateTime,
        ClosedAt = item.ClosedAt?.UtcDateTime
    };

    private static CashMovement ToCashMovement(ApiCashMovement item, Guid sessionId) => new()
    {
        Id = item.Id,
        CashSessionId = sessionId,
        Type = item.Type,
        Amount = item.Amount,
        Reason = item.Reason,
        CreatedAt = item.CreatedAt.UtcDateTime
    };

    private static StockMovement ToStockMovement(ApiStockMovement item) => new()
    {
        Id = item.Id,
        ProductId = item.ProductId,
        ProductName = item.ProductName,
        Quantity = item.Quantity,
        Type = item.Type,
        Reason = item.Reason,
        OperatorName = item.OperatorName,
        Observation = item.Observation,
        CreatedAt = item.CreatedAt.UtcDateTime
    };

    private static AuditLog ToAuditLog(ApiAuditLog item) => new()
    {
        Id = item.Id,
        OperatorName = item.OperatorName,
        Action = item.Action,
        EntityName = item.EntityName,
        EntityId = item.EntityId,
        Details = item.Details,
        CreatedAt = item.CreatedAt.UtcDateTime
    };

    private static StoredSale ToStoredSale(ApiSale item) => new(
        item.Number,
        item.Total,
        item.PaymentMethod,
        item.CreatedAt.UtcDateTime,
        item.Id,
        item.CashSessionId,
        item.CustomerId,
        item.OperatorName,
        item.Subtotal,
        item.Discount,
        item.AmountReceived,
        item.Status,
        null,
        string.Empty,
        item.Items.Select(line => new StoredSaleItem(
            line.ProductId,
            line.ProductName,
            line.Quantity,
            line.UnitPrice,
            line.Discount,
            line.LineTotal)).ToArray(),
        item.Payments.Select(payment => new StoredPayment(
            payment.Method,
            payment.Amount,
            payment.ReceivedAmount,
            payment.ChangeAmount)).ToArray());

    private sealed record Paged<T>(IReadOnlyList<T> Items, int TotalCount);
    private sealed record ApiProduct(Guid Id, string Sku, string? Barcode, string Name, string Description, Guid? CategoryId, decimal? CostPrice, decimal SalePrice, int StockQuantity, int MinimumStock, bool IsActive, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);
    private sealed record ApiStockMovement(Guid Id, Guid ProductId, string ProductName, int Quantity, string Type, string Reason, string OperatorName, string Observation, DateTimeOffset CreatedAt);
    private sealed record ApiCustomer(Guid Id, string Name, string Phone, string Email, string Document, bool IsActive, DateTimeOffset CreatedAt);
    private sealed record ApiCashSession(Guid Id, string OperatorName, decimal OpeningAmount, decimal ExpectedAmount, decimal? CountedAmount, decimal? Difference, bool IsOpen, DateTimeOffset OpenedAt, DateTimeOffset? ClosedAt);
    private sealed record ApiCashMovement(Guid Id, string Type, decimal Amount, string Reason, DateTimeOffset CreatedAt);
    private sealed record ApiAuditLog(Guid Id, string OperatorName, string Action, string EntityName, string EntityId, string Details, DateTimeOffset CreatedAt);
    private sealed record ApiSale(Guid Id, Guid CashSessionId, int Number, string Status, string OperatorName, Guid? CustomerId, decimal Subtotal, decimal Discount, decimal Total, string PaymentMethod, decimal AmountReceived, DateTimeOffset CreatedAt, IReadOnlyList<ApiSaleItem> Items, IReadOnlyList<ApiPayment> Payments);
    private sealed record ApiSaleItem(Guid ProductId, string ProductName, int Quantity, decimal UnitPrice, decimal Discount, decimal LineTotal);
    private sealed record ApiPayment(string Method, decimal Amount, decimal ReceivedAmount, decimal ChangeAmount);
}
