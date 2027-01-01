using GestaoPro.Application.Abstractions;
using GestaoPro.Core.Entities;
using Microsoft.EntityFrameworkCore;

namespace GestaoPro.Infrastructure.Persistence;

public abstract class EfCoreStoreDataStore : IStoreDataStore
{
    private readonly DbContextOptions _options;
    protected readonly object SyncRoot = new();
    protected DbContextOptions ContextOptions => _options;

    protected EfCoreStoreDataStore(DbContextOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    public IReadOnlyList<Product> LoadProducts()
    {
        using var db = CreateContext();
        return db.Products.AsNoTracking().OrderBy(item => item.Name).ToList();
    }

    public Product? LoadProduct(Guid productId)
    {
        using var db = CreateContext();
        return db.Products.AsNoTracking().SingleOrDefault(item => item.Id == productId);
    }

    public PagedResult<Product> SearchProducts(string? searchText, bool includeInactive, int skip, int take)
    {
        using var db = CreateContext();
        var query = db.Products.AsNoTracking().AsQueryable();
        if (!includeInactive)
        {
            query = query.Where(item => item.IsActive);
        }
        if (!string.IsNullOrWhiteSpace(searchText))
        {
            var term = searchText.Trim();
            var normalizedTerm = term.ToLower();
            query = query.Where(item =>
                item.Name.ToLower().Contains(normalizedTerm) ||
                item.Sku.ToLower().Contains(normalizedTerm) ||
                (item.Barcode != null && item.Barcode.ToLower().Contains(normalizedTerm)));
        }

        var totalCount = query.Count();
        var items = query
            .OrderBy(item => item.Name)
            .ThenBy(item => item.Sku)
            .Skip(skip)
            .Take(take)
            .ToArray();
        return new PagedResult<Product>(items, totalCount);
    }

    public PagedResult<StockMovement> LoadStockMovements(Guid productId, int skip, int take)
    {
        using var db = CreateContext();
        var query = db.StockMovements.AsNoTracking().Where(item => item.ProductId == productId);
        var totalCount = query.Count();
        var items = query
            .OrderByDescending(item => item.CreatedAt)
            .ThenByDescending(item => item.Id)
            .Skip(skip)
            .Take(take)
            .ToArray();
        return new PagedResult<StockMovement>(items, totalCount);
    }

    public IReadOnlyList<Category> LoadCategories()
    {
        using var db = CreateContext();
        return db.Categories.AsNoTracking().Where(item => item.IsActive).OrderBy(item => item.Name).ToList();
    }

    public IReadOnlyList<StoredSale> LoadSales()
    {
        using var db = CreateContext();
        return db.Sales.AsNoTracking()
            .Include(item => item.Items)
            .Include(item => item.Payments)
            .OrderBy(item => item.Number)
            .AsEnumerable()
            .Select(MapStoredSale)
            .ToList();
    }

    public StoredIdempotentSale? LoadSaleByIdempotencyKey(string idempotencyKey)
    {
        using var db = CreateContext();
        var sale = db.Sales.AsNoTracking()
            .Include(item => item.Items)
            .Include(item => item.Payments)
            .SingleOrDefault(item => item.IdempotencyKey == idempotencyKey);
        return sale?.IdempotencyRequestHash is string requestHash
            ? new StoredIdempotentSale(MapStoredSale(sale), requestHash)
            : null;
    }

    public IReadOnlyList<Customer> LoadCustomers()
    {
        using var db = CreateContext();
        return db.Customers.AsNoTracking().OrderBy(item => item.Name).ToList();
    }

    public IReadOnlyList<StockMovement> LoadStockMovements()
    {
        using var db = CreateContext();
        return db.StockMovements.AsNoTracking().OrderByDescending(item => item.CreatedAt).ToList();
    }

    public IReadOnlyList<CashMovement> LoadCashMovements()
    {
        using var db = CreateContext();
        return db.CashMovements.AsNoTracking().OrderByDescending(item => item.CreatedAt).ToList();
    }

    public IReadOnlyList<CashSession> LoadCashSessions()
    {
        using var db = CreateContext();
        return db.CashSessions.AsNoTracking().OrderByDescending(item => item.OpenedAt).ToList();
    }

    public IReadOnlyList<AuditLog> LoadAuditLogs()
    {
        using var db = CreateContext();
        return db.AuditLogs.AsNoTracking().OrderByDescending(item => item.CreatedAt).ToList();
    }

    public CashSession? LoadOpenCashSession()
    {
        using var db = CreateContext();
        return db.CashSessions.AsNoTracking().FirstOrDefault(item => item.IsOpen);
    }

    public decimal LoadExpectedCash(Guid cashSessionId)
    {
        using var db = CreateContext();
        var session = db.CashSessions.AsNoTracking().SingleOrDefault(item => item.Id == cashSessionId)
            ?? throw new InvalidOperationException("A sessão de caixa não foi encontrada.");
        if (!session.IsOpen)
        {
            return session.ExpectedAmount;
        }

        var cashPayments =
            from payment in db.Payments.AsNoTracking()
            join sale in db.Sales.AsNoTracking() on payment.SaleId equals sale.Id
            where payment.Method == "Dinheiro" &&
                sale.CashSessionId == cashSessionId &&
                sale.Status == "Concluída"
            select payment.Amount;
        var cashSales = cashPayments
            .AsEnumerable()
            .Sum();
        var cashAdjustments = db.CashMovements.AsNoTracking()
            .Where(item => item.CashSessionId == cashSessionId)
            .AsEnumerable()
            .Sum(item => item.Type == "Suprimento" ? item.Amount : -item.Amount);
        return session.OpeningAmount + cashSales + cashAdjustments;
    }

    public void AddCategory(Category category, string operatorName)
    {
        lock (SyncRoot)
        {
            using var db = CreateContext();
            db.Categories.Add(category);
            AddAudit(db, operatorName, "Cadastro", "Category", category.Id.ToString(), $"Categoria {category.Name} cadastrada.");
            db.SaveChanges();
        }
    }

    public void AddProduct(Product product, string operatorName)
    {
        lock (SyncRoot)
        {
            using var db = CreateContext();
            db.Products.Add(product);
            if (product.StockQuantity > 0)
            {
                db.StockMovements.Add(new StockMovement
                {
                    ProductId = product.Id,
                    ProductName = product.Name,
                    Quantity = product.StockQuantity,
                    Type = "Entrada inicial",
                    Reason = "Estoque informado no cadastro",
                    OperatorName = operatorName,
                    CreatedAt = DateTime.Now
                });
            }
            AddAudit(db, operatorName, "Cadastro", "Product", product.Id.ToString(), $"Produto {product.Name} cadastrado.");
            db.SaveChanges();
        }
    }

    public void UpdateProduct(Product product, string operatorName)
    {
        lock (SyncRoot)
        {
            using var db = CreateContext();
            var stored = db.Products.Single(item => item.Id == product.Id);
            stored.Name = product.Name;
            stored.Description = product.Description;
            stored.Sku = product.Sku;
            stored.Barcode = product.Barcode;
            stored.CategoryId = product.CategoryId;
            stored.CostPrice = product.CostPrice;
            stored.SalePrice = product.SalePrice;
            stored.MinimumStock = product.MinimumStock;
            stored.UpdatedAt = DateTime.Now;
            AddAudit(db, operatorName, "Atualização", "Product", product.Id.ToString(), $"Produto {product.Name} atualizado.");
            db.SaveChanges();
        }
    }

    public void SetProductActive(Guid productId, bool isActive, string operatorName)
    {
        lock (SyncRoot)
        {
            using var db = CreateContext();
            var product = db.Products.Single(item => item.Id == productId);
            product.IsActive = isActive;
            product.UpdatedAt = DateTime.Now;
            AddAudit(db, operatorName, isActive ? "Reativação" : "Inativação", "Product", productId.ToString(),
                $"Produto {product.Name} {(isActive ? "reativado" : "inativado")}.");
            db.SaveChanges();
        }
    }

    public void AdjustStock(Guid productId, StockMovement movement)
    {
        lock (SyncRoot)
        {
            using var db = CreateContext();
            using var transaction = db.Database.BeginTransaction();
            var stockUpdate = db.Products
                .Where(item => item.Id == productId);
            if (movement.Quantity < 0)
            {
                stockUpdate = stockUpdate.Where(item => item.StockQuantity >= -movement.Quantity);
            }
            var updated = stockUpdate.ExecuteUpdate(setters => setters
                .SetProperty(item => item.StockQuantity, item => item.StockQuantity + movement.Quantity));
            if (updated != 1)
            {
                throw new InvalidOperationException("O estoque foi alterado por outra operação. Atualize os dados e tente novamente.");
            }
            db.StockMovements.Add(movement);
            AddAudit(db, movement.OperatorName, "Ajuste de estoque", "Product", productId.ToString(),
                $"{movement.Type} de {Math.Abs(movement.Quantity)} unidade(s): {movement.Reason}");
            db.SaveChanges();
            transaction.Commit();
        }
    }

    public void OpenCash(CashSession session)
    {
        lock (SyncRoot)
        {
            using var db = CreateContext();
            if (db.CashSessions.Any(item => item.IsOpen))
            {
                throw new InvalidOperationException("Já existe uma sessão de caixa aberta.");
            }
            db.CashSessions.Add(session);
            AddAudit(db, session.OperatorName, "Abertura de caixa", "CashSession", session.Id.ToString(),
                $"Saldo inicial: {session.OpeningAmount:C2}.");
            try
            {
                db.SaveChanges();
            }
            catch (DbUpdateException exception)
            {
                if (LoadOpenCashSession() is not null)
                {
                    throw new InvalidOperationException("Já existe uma sessão de caixa aberta.", exception);
                }
                throw;
            }
        }
    }

    public void AddCashMovement(CashMovement movement)
    {
        lock (SyncRoot)
        {
            using var db = CreateContext();
            using var transaction = db.Database.BeginTransaction();
            var lockedSessionCount = db.CashSessions
                .Where(item => item.Id == movement.CashSessionId && item.IsOpen)
                .ExecuteUpdate(setters => setters.SetProperty(item => item.ExpectedAmount, item => item.ExpectedAmount));
            if (lockedSessionCount != 1)
            {
                throw new InvalidOperationException("A sessão de caixa não está mais aberta.");
            }
            var session = db.CashSessions.Single(item => item.Id == movement.CashSessionId && item.IsOpen);
            db.CashMovements.Add(movement);
            AddAudit(db, movement.OperatorName, movement.Type, "CashSession", session.Id.ToString(),
                $"{movement.Amount:C2}: {movement.Reason}");
            db.SaveChanges();
            transaction.Commit();
        }
    }

    public decimal CloseCash(CashSession session, decimal countedAmount)
    {
        lock (SyncRoot)
        {
            using var db = CreateContext();
            using var transaction = db.Database.BeginTransaction();
            var lockedSessionCount = db.CashSessions
                .Where(item => item.Id == session.Id && item.IsOpen)
                .ExecuteUpdate(setters => setters.SetProperty(item => item.ExpectedAmount, item => item.ExpectedAmount));
            if (lockedSessionCount != 1)
            {
                throw new InvalidOperationException("A sessão de caixa não está mais aberta.");
            }
            var storedSession = db.CashSessions.Single(item => item.Id == session.Id);
            var cashPayments =
                from payment in db.Payments.AsNoTracking()
                join sale in db.Sales.AsNoTracking() on payment.SaleId equals sale.Id
                where payment.Method == "Dinheiro" &&
                    sale.CashSessionId == session.Id &&
                    sale.Status == "Concluída"
                select payment.Amount;
            var cashSales = cashPayments.AsEnumerable().Sum();
            var cashAdjustments = db.CashMovements.AsNoTracking()
                .Where(item => item.CashSessionId == session.Id)
                .AsEnumerable()
                .Sum(item => item.Type == "Suprimento" ? item.Amount : -item.Amount);
            var expectedAmount = storedSession.OpeningAmount + cashSales + cashAdjustments;
            storedSession.ExpectedAmount = expectedAmount;
            storedSession.CountedAmount = countedAmount;
            storedSession.Difference = countedAmount - expectedAmount;
            storedSession.ClosedAt = DateTime.Now;
            storedSession.IsOpen = false;
            AddAudit(db, session.OperatorName, "Fechamento de caixa", "CashSession", session.Id.ToString(),
                $"Esperado: {expectedAmount:C2}; contado: {countedAmount:C2}; diferença: {storedSession.Difference:C2}.");
            db.SaveChanges();
            transaction.Commit();
            return expectedAmount;
        }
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
        lock (SyncRoot)
        {
            try
            {
                using var db = CreateContext();
                using var transaction = db.Database.BeginTransaction();
                if (!string.IsNullOrEmpty(idempotencyKey))
                {
                    var existing = FindIdempotentSale(db, idempotencyKey);
                    if (existing is not null)
                    {
                        return ResolveIdempotency(existing, idempotencyRequestHash);
                    }
                }

                var lockedSessionCount = db.CashSessions
                    .Where(item => item.Id == session.Id && item.IsOpen)
                    .ExecuteUpdate(setters => setters.SetProperty(item => item.ExpectedAmount, item => item.ExpectedAmount));
                if (lockedSessionCount != 1)
                {
                    throw new InvalidOperationException("A sessão de caixa não está mais aberta.");
                }
                if (!string.IsNullOrEmpty(idempotencyKey))
                {
                    var existing = FindIdempotentSale(db, idempotencyKey);
                    if (existing is not null)
                    {
                        return ResolveIdempotency(existing, idempotencyRequestHash);
                    }
                }

                var storedSession = db.CashSessions.Single(item => item.Id == session.Id);
                if (customerId is not null && !db.Customers.Any(item => item.Id == customerId && item.IsActive))
                {
                    throw new InvalidOperationException("O cliente selecionado não está ativo.");
                }

                var sale = new Sale
                {
                    Number = (db.Sales.Select(item => (int?)item.Number).Max() ?? 0) + 1,
                    CashSessionId = storedSession.Id,
                    CustomerId = customerId,
                    OperatorName = operatorName,
                    Subtotal = subtotal,
                    Discount = discount,
                    Total = total,
                    PaymentMethod = payments.Select(payment => payment.Method).Distinct().Count() == 1
                        ? payments[0].Method
                        : "Misto",
                    AmountReceived = payments.Sum(payment => payment.ReceivedAmount),
                    CreatedAt = createdAt,
                    IdempotencyKey = idempotencyKey,
                    IdempotencyRequestHash = idempotencyRequestHash,
                    Items = items.Select(item => new SaleItem
                    {
                        ProductId = item.ProductId,
                        ProductName = item.ProductName,
                        Quantity = item.Quantity,
                        UnitPrice = item.UnitPrice,
                        Discount = item.Discount,
                        LineTotal = item.UnitPrice * item.Quantity - item.Discount
                    }).ToList(),
                    Payments = payments.Select(payment => new Payment
                    {
                        Method = payment.Method,
                        Amount = payment.Amount,
                        ReceivedAmount = payment.ReceivedAmount,
                        ChangeAmount = payment.ChangeAmount,
                        CreatedAt = createdAt
                    }).ToList()
                };

                foreach (var item in items)
                {
                    var product = db.Products.AsNoTracking()
                        .SingleOrDefault(candidate => candidate.Id == item.ProductId && candidate.IsActive)
                        ?? throw new InvalidOperationException("Um produto da venda não está mais disponível.");
                    if (item.Quantity <= 0)
                    {
                        throw new InvalidOperationException("A quantidade do item da venda deve ser positiva.");
                    }
                    var stockUpdated = db.Products
                        .Where(candidate => candidate.Id == item.ProductId &&
                            candidate.IsActive &&
                            candidate.StockQuantity >= item.Quantity)
                        .ExecuteUpdate(setters => setters
                            .SetProperty(candidate => candidate.StockQuantity, candidate => candidate.StockQuantity - item.Quantity)
                            .SetProperty(candidate => candidate.UpdatedAt, createdAt));
                    if (stockUpdated != 1)
                    {
                        throw new InvalidOperationException($"Estoque insuficiente para {product.Name}.");
                    }

                    db.StockMovements.Add(new StockMovement
                    {
                        ProductId = product.Id,
                        ProductName = product.Name,
                        Quantity = -item.Quantity,
                        Type = "Venda",
                        Reason = $"Venda #{sale.Number}",
                        OperatorName = operatorName,
                        CreatedAt = createdAt
                    });
                }

                db.Sales.Add(sale);
                AddAudit(db, operatorName, "Conclusão de venda", "Sale", sale.Id.ToString(),
                    $"Venda #{sale.Number} concluída. Total: {total:C2}.");
                db.SaveChanges();
                transaction.Commit();
                return new StoredSaleResult(sale.Number, sale.Id);
            }
            catch (Microsoft.EntityFrameworkCore.DbUpdateException) when (!string.IsNullOrEmpty(idempotencyKey))
            {
                var existing = LoadSaleByIdempotencyKey(idempotencyKey);
                if (existing is not null)
                {
                    return ResolveIdempotency(existing, idempotencyRequestHash);
                }
                throw;
            }
        }
    }

    public void CancelSale(Guid saleId, string reason, string operatorName, DateTime cancelledAt)
    {
        lock (SyncRoot)
        {
            using var db = CreateContext();
            using var transaction = db.Database.BeginTransaction();
            var sale = db.Sales
                .Include(item => item.Items)
                .Include(item => item.Payments)
                .SingleOrDefault(item => item.Id == saleId)
                ?? throw new InvalidOperationException("A venda selecionada não existe.");
            if (sale.Status != "Concluída")
            {
                throw new InvalidOperationException("Somente vendas concluídas podem ser canceladas.");
            }
            var openSaleSessionCount = db.CashSessions
                .Where(item => item.Id == sale.CashSessionId && item.IsOpen)
                .ExecuteUpdate(setters => setters.SetProperty(item => item.ExpectedAmount, item => item.ExpectedAmount));
            if (openSaleSessionCount != 1)
            {
                throw new InvalidOperationException("Cancele a venda durante a sessão de caixa em que ela foi registrada.");
            }

            foreach (var item in sale.Items)
            {
                var product = db.Products.Single(candidate => candidate.Id == item.ProductId);
                product.StockQuantity += item.Quantity;
                product.UpdatedAt = cancelledAt;
                db.StockMovements.Add(new StockMovement
                {
                    ProductId = product.Id,
                    ProductName = item.ProductName,
                    Quantity = item.Quantity,
                    Type = "Cancelamento",
                    Reason = $"Estorno da venda #{sale.Number}: {reason}",
                    OperatorName = operatorName,
                    CreatedAt = cancelledAt
                });
            }

            sale.Status = "Cancelada";
            sale.CancelledAt = cancelledAt;
            sale.CancellationReason = reason;
            AddAudit(db, operatorName, "Cancelamento de venda", "Sale", sale.Id.ToString(),
                $"Venda #{sale.Number} cancelada. Motivo: {reason}.");
            db.SaveChanges();
            transaction.Commit();
        }
    }

    public void SaveCustomer(Customer customer, string operatorName)
    {
        lock (SyncRoot)
        {
            using var db = CreateContext();
            var stored = db.Customers.SingleOrDefault(item => item.Id == customer.Id);
            if (stored is null)
            {
                db.Customers.Add(customer);
                AddAudit(db, operatorName, "Cadastro", "Customer", customer.Id.ToString(), $"Cliente {customer.Name} cadastrado.");
            }
            else
            {
                stored.Name = customer.Name;
                stored.Phone = customer.Phone;
                stored.Email = customer.Email;
                stored.Document = customer.Document;
                AddAudit(db, operatorName, "Atualização", "Customer", customer.Id.ToString(), $"Cliente {customer.Name} atualizado.");
            }
            db.SaveChanges();
        }
    }

    public void SetCustomerActive(Guid customerId, bool isActive, string operatorName)
    {
        lock (SyncRoot)
        {
            using var db = CreateContext();
            var customer = db.Customers.Single(item => item.Id == customerId);
            customer.IsActive = isActive;
            AddAudit(db, operatorName, isActive ? "Reativação" : "Inativação", "Customer", customerId.ToString(),
                $"Cliente {customer.Name} {(isActive ? "reativado" : "inativado")}.");
            db.SaveChanges();
        }
    }

    public void WriteAuditLog(AuditLog entry)
    {
        using var db = CreateContext();
        db.AuditLogs.Add(entry);
        db.SaveChanges();
    }

    public virtual void CreateBackup(string destinationPath)
    {
        throw new NotSupportedException("A implementação de backup não está disponível para este provedor de banco.");
    }

    public virtual string RestoreBackup(string sourcePath)
    {
        throw new NotSupportedException("A implementação de restauração não está disponível para este provedor de banco.");
    }

    private static void AddAudit(
        StoreDbContext db,
        string operatorName,
        string action,
        string entityName,
        string entityId,
        string details)
    {
        db.AuditLogs.Add(new AuditLog
        {
            OperatorName = operatorName,
            Action = action,
            EntityName = entityName,
            EntityId = entityId,
            Details = details,
            CreatedAt = DateTime.Now
        });
    }

    private static StoredIdempotentSale? FindIdempotentSale(StoreDbContext db, string idempotencyKey)
    {
        var sale = db.Sales.AsNoTracking()
            .Include(item => item.Items)
            .Include(item => item.Payments)
            .SingleOrDefault(item => item.IdempotencyKey == idempotencyKey);
        return sale?.IdempotencyRequestHash is string requestHash
            ? new StoredIdempotentSale(MapStoredSale(sale), requestHash)
            : null;
    }

    private static StoredSaleResult ResolveIdempotency(
        StoredIdempotentSale existing,
        string? requestHash)
    {
        if (string.IsNullOrWhiteSpace(requestHash) ||
            !System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
                System.Text.Encoding.UTF8.GetBytes(existing.RequestHash),
                System.Text.Encoding.UTF8.GetBytes(requestHash)))
        {
            throw new IdempotencyConflictException();
        }
        return new StoredSaleResult(existing.Sale.Number, existing.Sale.Id, WasReplay: true);
    }

    private static StoredSale MapStoredSale(Sale item) => new(
        item.Number,
        item.Total,
        item.PaymentMethod,
        item.CreatedAt,
        item.Id,
        item.CashSessionId,
        item.CustomerId,
        item.OperatorName,
        item.Subtotal,
        item.Discount,
        item.AmountReceived,
        item.Status,
        item.CancelledAt,
        item.CancellationReason,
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

    protected virtual StoreDbContext CreateContext() => new(_options);
}
