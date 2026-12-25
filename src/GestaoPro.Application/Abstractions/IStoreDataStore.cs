using GestaoPro.Core.Entities;

namespace GestaoPro.Application.Abstractions;

public sealed record StoredPayment(string Method, decimal Amount, decimal ReceivedAmount, decimal ChangeAmount);
public sealed record StoredSaleResult(int Number, Guid Id, bool WasReplay = false);
public sealed record StoredIdempotentSale(StoredSale Sale, string RequestHash);
public sealed record PagedResult<T>(IReadOnlyList<T> Items, int TotalCount);
public sealed record StoredSaleItem(Guid ProductId, string ProductName, int Quantity, decimal UnitPrice, decimal Discount, decimal LineTotal);
public sealed record StoredSale(
    int Number,
    decimal Total,
    string PaymentMethod,
    DateTime CreatedAt,
    Guid Id,
    Guid CashSessionId,
    Guid? CustomerId,
    string OperatorName,
    decimal Subtotal,
    decimal Discount,
    decimal AmountReceived,
    string Status,
    DateTime? CancelledAt,
    string CancellationReason,
    IReadOnlyList<StoredSaleItem> Items,
    IReadOnlyList<StoredPayment> Payments);
public sealed record SaleItemWrite(Guid ProductId, string ProductName, int Quantity, decimal UnitPrice, decimal Discount);
public sealed class IdempotencyConflictException()
    : InvalidOperationException("A chave de idempotência já foi usada com uma requisição diferente.");

public interface IStoreDataStore
{
    IReadOnlyList<Category> LoadCategories();
    IReadOnlyList<Product> LoadProducts();
    Product? LoadProduct(Guid productId);
    PagedResult<Product> SearchProducts(string? searchText, bool includeInactive, int skip, int take);
    PagedResult<StockMovement> LoadStockMovements(Guid productId, int skip, int take);
    IReadOnlyList<StoredSale> LoadSales();
    StoredIdempotentSale? LoadSaleByIdempotencyKey(string idempotencyKey);
    IReadOnlyList<Customer> LoadCustomers();
    IReadOnlyList<StockMovement> LoadStockMovements();
    IReadOnlyList<CashMovement> LoadCashMovements();
    IReadOnlyList<CashSession> LoadCashSessions();
    IReadOnlyList<AuditLog> LoadAuditLogs();
    CashSession? LoadOpenCashSession();
    decimal LoadCashSales(Guid cashSessionId);
    decimal LoadCashMovementsTotal(Guid cashSessionId);
    void AddCategory(Category category, string operatorName);
    void AddProduct(Product product, string operatorName);
    void UpdateProduct(Product product, string operatorName);
    void SetProductActive(Guid productId, bool isActive, string operatorName);
    void AdjustStock(Guid productId, StockMovement movement);
    void OpenCash(CashSession session);
    void AddCashMovement(CashMovement movement);
    decimal CloseCash(CashSession session, decimal countedAmount);
    StoredSaleResult CompleteSale(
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
        string? idempotencyRequestHash = null);
    void CancelSale(Guid saleId, string reason, string operatorName, DateTime cancelledAt);
    void SaveCustomer(Customer customer, string operatorName);
    void SetCustomerActive(Guid customerId, bool isActive, string operatorName);
    void WriteAuditLog(AuditLog entry);
    void CreateBackup(string destinationPath);
    string RestoreBackup(string sourcePath);
}
