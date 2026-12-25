using GestaoPro.Core.Entities;
using GestaoPro.Application.Abstractions;

namespace GestaoPro.Application.Services;

public sealed record OperationResult(bool Succeeded, string Message, Guid? EntityId = null)
{
    public static OperationResult Success(string message, Guid? entityId = null) => new(true, message, entityId);
    public static OperationResult Failure(string message) => new(false, message);
}

public sealed record SaleLineRequest(Guid ProductId, int Quantity, decimal Discount = 0);
public sealed record PaymentRequest(string Method, decimal Amount, decimal ReceivedAmount);
public sealed record SaleItemRecord(Guid ProductId, string ProductName, int Quantity, decimal UnitPrice, decimal Discount, decimal LineTotal);
public sealed record PaymentRecord(string Method, decimal Amount, decimal ReceivedAmount, decimal ChangeAmount);
public sealed record SaleRecord(
    int Number,
    decimal Total,
    string PaymentMethod,
    DateTime CreatedAt,
    Guid Id = default,
    Guid CashSessionId = default,
    Guid? CustomerId = null,
    string OperatorName = "",
    decimal Subtotal = 0,
    decimal Discount = 0,
    decimal AmountReceived = 0,
    string Status = "Concluída",
    DateTime? CancelledAt = null,
    string CancellationReason = "",
    IReadOnlyList<SaleItemRecord>? Items = null,
    IReadOnlyList<PaymentRecord>? Payments = null);

public sealed class StoreOperationsService
{
    private static readonly string[] AllowedPaymentMethods =
        ["Dinheiro", "Cartão de débito", "Cartão de crédito", "PIX", "Outros"];

    private readonly IStoreDataStore? _dataStore;
    private readonly List<Category> _categories;
    private readonly List<Product> _products;
    private readonly List<SaleRecord> _sales;
    private readonly List<Customer> _customers;
    private readonly List<StockMovement> _stockMovements;
    private readonly List<CashMovement> _cashMovements;
    private readonly List<CashSession> _cashSessions;
    private readonly List<AuditLog> _auditLogs;
    private readonly string _operatorName;
    private readonly string _role;
    private readonly decimal _maximumDiscountPercent;
    private CashSession? _openCashSession;
    private decimal _cashSales;
    private decimal _cashAdjustments;

    public bool CashIsOpen => _openCashSession is not null;
    public decimal ExpectedCash => (_openCashSession?.OpeningAmount ?? 0) + _cashSales + _cashAdjustments;
    public int SaleCount => _sales.Count(sale => sale.Status == "Concluída");
    public decimal SalesTotal => _sales.Where(sale => sale.Status == "Concluída").Sum(sale => sale.Total);
    public IReadOnlyList<Category> Categories => _categories;
    public IReadOnlyList<Product> Products => _products;
    public IReadOnlyList<SaleRecord> Sales => _sales;
    public IReadOnlyList<Customer> Customers => _customers;
    public IReadOnlyList<StockMovement> StockMovements => _stockMovements;
    public IReadOnlyList<CashMovement> CashMovements => _cashMovements;
    public IReadOnlyList<CashSession> CashSessions => _cashSessions;
    public IReadOnlyList<AuditLog> AuditLogs => _auditLogs;
    public bool IsAdministrator => _role == "Administrador";
    public string OperatorName => _operatorName;

    public StoreOperationsService() : this(null, "Administrador", "Administrador")
    {
    }

    public StoreOperationsService(IStoreDataStore? dataStore) : this(dataStore, "Administrador", "Administrador")
    {
    }

    public StoreOperationsService(
        IStoreDataStore? dataStore,
        string operatorName,
        string role,
        decimal maximumDiscountPercent = 100m)
    {
        _dataStore = dataStore;
        _operatorName = string.IsNullOrWhiteSpace(operatorName) ? "Usuário" : operatorName.Trim();
        _role = role;
        _maximumDiscountPercent = Math.Clamp(maximumDiscountPercent, 0m, 100m);
        _categories = dataStore?.LoadCategories().ToList() ?? [];
        _products = dataStore?.LoadProducts().ToList() ?? [];
        _customers = dataStore?.LoadCustomers().ToList() ?? [];
        _stockMovements = dataStore?.LoadStockMovements().ToList() ?? [];
        _cashMovements = dataStore?.LoadCashMovements().ToList() ?? [];
        _cashSessions = dataStore?.LoadCashSessions().ToList() ?? [];
        _auditLogs = dataStore?.LoadAuditLogs().ToList() ?? [];
        _sales = dataStore?.LoadSales().Select(MapSale).ToList() ?? [];
        _openCashSession = dataStore?.LoadOpenCashSession();
        if (_openCashSession is not null)
        {
            _cashSales = dataStore!.LoadCashSales(_openCashSession.Id);
            _cashAdjustments = dataStore.LoadCashMovementsTotal(_openCashSession.Id);
        }
    }

    public Product? FindActiveProductByBarcode(string barcode)
    {
        if (string.IsNullOrWhiteSpace(barcode))
        {
            return null;
        }

        var normalizedBarcode = barcode.Trim();
        return _products.FirstOrDefault(product =>
            product.IsActive &&
            string.Equals(product.Barcode?.Trim(), normalizedBarcode, StringComparison.OrdinalIgnoreCase));
    }

    public IReadOnlyList<Product> SearchActiveProducts(string searchText)
    {
        var query = searchText.Trim();
        return _products
            .Where(product => product.IsActive && product.StockQuantity > 0)
            .Where(product => query.Length == 0 ||
                product.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                product.Sku.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                (product.Barcode?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false))
            .OrderBy(product => product.Name)
            .ToArray();
    }

    public OperationResult AddCategory(string name)
    {
        if (!IsAdministrator)
        {
            return OperationResult.Failure("Somente um administrador pode gerenciar categorias.");
        }
        name = name.Trim();
        if (name.Length == 0)
        {
            return OperationResult.Failure("Informe o nome da categoria.");
        }
        if (_categories.Any(category => category.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            return OperationResult.Failure("Já existe uma categoria com esse nome.");
        }

        var category = new Category { Name = name };
        _dataStore?.AddCategory(category, _operatorName);
        _categories.Add(category);
        AddMemoryAudit("Cadastro", "Category", category.Id.ToString(), $"Categoria {name} cadastrada.");
        return OperationResult.Success("Categoria cadastrada.", category.Id);
    }

    public OperationResult AddProduct(
        string name,
        string sku,
        string? barcode,
        decimal costPrice,
        decimal salePrice,
        int quantity,
        int minimumStock,
        string description = "",
        Guid? categoryId = null)
    {
        if (!IsAdministrator)
        {
            return OperationResult.Failure("Somente um administrador pode cadastrar produtos.");
        }
        name = name.Trim();
        sku = sku.Trim();
        barcode = string.IsNullOrWhiteSpace(barcode) ? null : barcode.Trim();
        description = description.Trim();

        var validation = ValidateProduct(name, sku, barcode, costPrice, salePrice, quantity, minimumStock, categoryId, null);
        if (validation is not null)
        {
            return OperationResult.Failure(validation);
        }

        var product = new Product
        {
            Name = name,
            Description = description,
            Sku = sku,
            Barcode = barcode,
            CategoryId = categoryId,
            CostPrice = costPrice,
            SalePrice = salePrice,
            StockQuantity = quantity,
            MinimumStock = minimumStock
        };
        _dataStore?.AddProduct(product, _operatorName);
        _products.Add(product);
        if (quantity > 0)
        {
            _stockMovements.Insert(0, new StockMovement
            {
                ProductId = product.Id,
                ProductName = product.Name,
                Quantity = quantity,
                Type = "Entrada inicial",
                Reason = "Estoque informado no cadastro",
                OperatorName = _operatorName,
                CreatedAt = product.CreatedAt
            });
        }
        AddMemoryAudit("Cadastro", "Product", product.Id.ToString(), $"Produto {name} cadastrado.");
        return OperationResult.Success("Produto cadastrado com sucesso.", product.Id);
    }

    public OperationResult UpdateProduct(Product updatedProduct)
    {
        if (!IsAdministrator)
        {
            return OperationResult.Failure("Somente um administrador pode editar produtos.");
        }
        var current = _products.FirstOrDefault(product => product.Id == updatedProduct.Id);
        if (current is null)
        {
            return OperationResult.Failure("Produto não encontrado.");
        }
        var validation = ValidateProduct(
            updatedProduct.Name.Trim(),
            updatedProduct.Sku.Trim(),
            string.IsNullOrWhiteSpace(updatedProduct.Barcode) ? null : updatedProduct.Barcode.Trim(),
            updatedProduct.CostPrice,
            updatedProduct.SalePrice,
            0,
            updatedProduct.MinimumStock,
            updatedProduct.CategoryId,
            current.Id);
        if (validation is not null)
        {
            return OperationResult.Failure(validation);
        }

        var normalized = new Product
        {
            Id = current.Id,
            Name = updatedProduct.Name.Trim(),
            Description = updatedProduct.Description.Trim(),
            Sku = updatedProduct.Sku.Trim(),
            Barcode = string.IsNullOrWhiteSpace(updatedProduct.Barcode) ? null : updatedProduct.Barcode.Trim(),
            CategoryId = updatedProduct.CategoryId,
            CostPrice = updatedProduct.CostPrice,
            SalePrice = updatedProduct.SalePrice,
            StockQuantity = current.StockQuantity,
            MinimumStock = updatedProduct.MinimumStock,
            IsActive = current.IsActive,
            CreatedAt = current.CreatedAt,
            UpdatedAt = DateTime.Now
        };
        _dataStore?.UpdateProduct(normalized, _operatorName);
        CopyProduct(normalized, current);
        AddMemoryAudit("Atualização", "Product", current.Id.ToString(), $"Produto {current.Name} atualizado.");
        return OperationResult.Success("Produto atualizado.");
    }

    public OperationResult SetProductActive(Guid productId, bool isActive)
    {
        if (!IsAdministrator)
        {
            return OperationResult.Failure("Somente um administrador pode inativar produtos.");
        }
        var product = _products.FirstOrDefault(item => item.Id == productId);
        if (product is null)
        {
            return OperationResult.Failure("Produto não encontrado.");
        }
        if (product.IsActive == isActive)
        {
            return OperationResult.Failure(isActive ? "O produto já está ativo." : "O produto já está inativo.");
        }

        _dataStore?.SetProductActive(productId, isActive, _operatorName);
        product.IsActive = isActive;
        product.UpdatedAt = DateTime.Now;
        AddMemoryAudit(isActive ? "Reativação" : "Inativação", "Product", productId.ToString(),
            $"Produto {product.Name} {(isActive ? "reativado" : "inativado")}.");
        return OperationResult.Success(isActive ? "Produto reativado." : "Produto inativado.");
    }

    public OperationResult AdjustStock(Guid productId, int quantity, bool isEntry, string reason, string observation = "")
    {
        if (!IsAdministrator)
        {
            return OperationResult.Failure("Somente um administrador pode ajustar o estoque.");
        }
        var product = _products.FirstOrDefault(item => item.Id == productId && item.IsActive);
        if (product is null)
        {
            return OperationResult.Failure("Selecione um produto ativo.");
        }
        if (quantity <= 0)
        {
            return OperationResult.Failure("A quantidade deve ser maior que zero.");
        }
        if (string.IsNullOrWhiteSpace(reason))
        {
            return OperationResult.Failure("Informe o motivo da movimentação.");
        }
        if (!isEntry && quantity > product.StockQuantity)
        {
            return OperationResult.Failure("A saída não pode ser maior que o estoque disponível.");
        }

        var movement = new StockMovement
        {
            ProductId = product.Id,
            ProductName = product.Name,
            Quantity = isEntry ? quantity : -quantity,
            Type = isEntry ? "Entrada" : "Saída",
            Reason = reason.Trim(),
            OperatorName = _operatorName,
            Observation = observation.Trim(),
            CreatedAt = DateTime.Now
        };
        var newStockQuantity = product.StockQuantity + movement.Quantity;
        _dataStore?.AdjustStock(product.Id, movement);
        product.StockQuantity = newStockQuantity;
        _stockMovements.Insert(0, movement);
        AddMemoryAudit("Ajuste de estoque", "Product", product.Id.ToString(),
            $"{movement.Type} de {quantity} unidade(s): {movement.Reason}");
        return OperationResult.Success($"Estoque atualizado. Saldo atual: {product.StockQuantity}.");
    }

    public OperationResult AddCustomer(string name, string phone, string email, string document)
    {
        name = name.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            return OperationResult.Failure("Informe o nome do cliente.");
        }
        if (!string.IsNullOrWhiteSpace(email) &&
            !System.Net.Mail.MailAddress.TryCreate(email.Trim(), out _))
        {
            return OperationResult.Failure("Informe um e-mail válido.");
        }

        var customer = new Customer
        {
            Name = name,
            Phone = phone.Trim(),
            Email = email.Trim(),
            Document = document.Trim()
        };
        _dataStore?.SaveCustomer(customer, _operatorName);
        _customers.Add(customer);
        AddMemoryAudit("Cadastro", "Customer", customer.Id.ToString(), $"Cliente {name} cadastrado.");
        return OperationResult.Success("Cliente cadastrado.", customer.Id);
    }

    public OperationResult UpdateCustomer(Customer updatedCustomer)
    {
        if (!IsAdministrator)
        {
            return OperationResult.Failure("Somente um administrador pode editar clientes.");
        }
        var customer = _customers.FirstOrDefault(item => item.Id == updatedCustomer.Id);
        if (customer is null)
        {
            return OperationResult.Failure("Cliente não encontrado.");
        }
        var name = updatedCustomer.Name.Trim();
        if (name.Length == 0)
        {
            return OperationResult.Failure("Informe o nome do cliente.");
        }
        if (!string.IsNullOrWhiteSpace(updatedCustomer.Email) &&
            !System.Net.Mail.MailAddress.TryCreate(updatedCustomer.Email.Trim(), out _))
        {
            return OperationResult.Failure("Informe um e-mail válido.");
        }
        customer.Name = name;
        customer.Phone = updatedCustomer.Phone.Trim();
        customer.Email = updatedCustomer.Email.Trim();
        customer.Document = updatedCustomer.Document.Trim();
        _dataStore?.SaveCustomer(customer, _operatorName);
        AddMemoryAudit("Atualização", "Customer", customer.Id.ToString(), $"Cliente {name} atualizado.");
        return OperationResult.Success("Cliente atualizado.");
    }

    public OperationResult SetCustomerActive(Guid customerId, bool isActive)
    {
        if (!IsAdministrator)
        {
            return OperationResult.Failure("Somente um administrador pode inativar clientes.");
        }
        var customer = _customers.FirstOrDefault(item => item.Id == customerId);
        if (customer is null)
        {
            return OperationResult.Failure("Cliente não encontrado.");
        }
        if (customer.IsActive == isActive)
        {
            return OperationResult.Failure(isActive ? "O cliente já está ativo." : "O cliente já está inativo.");
        }
        _dataStore?.SetCustomerActive(customerId, isActive, _operatorName);
        customer.IsActive = isActive;
        AddMemoryAudit(isActive ? "Reativação" : "Inativação", "Customer", customerId.ToString(),
            $"Cliente {customer.Name} {(isActive ? "reativado" : "inativado")}.");
        return OperationResult.Success(isActive ? "Cliente reativado." : "Cliente inativado.");
    }

    public OperationResult OpenCash(decimal openingAmount)
    {
        if (CashIsOpen)
        {
            return OperationResult.Failure("Já existe um caixa aberto.");
        }
        if (openingAmount < 0)
        {
            return OperationResult.Failure("O saldo inicial não pode ser negativo.");
        }

        var session = new CashSession
        {
            OpeningAmount = openingAmount,
            ExpectedAmount = openingAmount,
            OperatorName = _operatorName,
            OpenedAt = DateTime.Now
        };
        _dataStore?.OpenCash(session);
        _openCashSession = session;
        _cashSales = 0;
        _cashAdjustments = 0;
        _cashSessions.Insert(0, session);
        AddMemoryAudit("Abertura de caixa", "CashSession", session.Id.ToString(), $"Saldo inicial: {openingAmount:C2}.");
        return OperationResult.Success("Caixa aberto com sucesso.", session.Id);
    }

    public OperationResult AddCashMovement(string type, decimal amount, string reason)
    {
        if (_openCashSession is null)
        {
            return OperationResult.Failure("Abra o caixa antes de registrar uma movimentação.");
        }
        if (type is not ("Suprimento" or "Sangria"))
        {
            return OperationResult.Failure("Selecione suprimento ou sangria.");
        }
        if (amount <= 0)
        {
            return OperationResult.Failure("O valor deve ser maior que zero.");
        }
        if (string.IsNullOrWhiteSpace(reason))
        {
            return OperationResult.Failure("Informe o motivo da movimentação.");
        }
        if (type == "Sangria" && amount > ExpectedCash)
        {
            return OperationResult.Failure("A sangria não pode exceder o saldo esperado do caixa.");
        }

        var movement = new CashMovement
        {
            CashSessionId = _openCashSession.Id,
            Type = type,
            Amount = amount,
            Reason = reason.Trim(),
            OperatorName = _operatorName,
            CreatedAt = DateTime.Now
        };
        _dataStore?.AddCashMovement(movement);
        _cashMovements.Insert(0, movement);
        _cashAdjustments += type == "Suprimento" ? amount : -amount;
        AddMemoryAudit(type, "CashSession", movement.CashSessionId.ToString(), $"{amount:C2}: {movement.Reason}");
        return OperationResult.Success($"{type} registrado.", movement.Id);
    }

    public OperationResult CloseCash(decimal countedAmount)
    {
        if (_openCashSession is null)
        {
            return OperationResult.Failure("Não há caixa aberto para fechar.");
        }
        if (countedAmount < 0)
        {
            return OperationResult.Failure("O valor contado não pode ser negativo.");
        }

        var expectedCash = _dataStore?.CloseCash(_openCashSession, countedAmount) ?? ExpectedCash;
        var difference = countedAmount - expectedCash;
        _openCashSession.ExpectedAmount = expectedCash;
        _openCashSession.CountedAmount = countedAmount;
        _openCashSession.Difference = difference;
        _openCashSession.ClosedAt = DateTime.Now;
        _openCashSession.IsOpen = false;
        AddMemoryAudit("Fechamento de caixa", "CashSession", _openCashSession.Id.ToString(),
            $"Esperado: {expectedCash:C2}; contado: {countedAmount:C2}; diferença: {difference:C2}.");
        _openCashSession = null;
        return OperationResult.Success(
            $"Caixa fechado. Esperado: {expectedCash:C2}; contado: {countedAmount:C2}; diferença: {difference:C2}.");
    }

    public OperationResult CompleteSale(IReadOnlyCollection<SaleLineRequest> lines, decimal amountReceived, string paymentMethod)
    {
        var subtotal = lines
            .GroupBy(line => line.ProductId)
            .Sum(group => (_products.FirstOrDefault(product => product.Id == group.Key)?.SalePrice ?? 0) * group.Sum(line => line.Quantity));
        var received = paymentMethod == "Dinheiro" ? amountReceived : subtotal;
        var result = CompleteSale(
            lines,
            [new PaymentRequest(paymentMethod, subtotal, received)],
            0,
            null);
        return result.Succeeded && paymentMethod != "Dinheiro"
            ? OperationResult.Success($"{result.Message} Registro feito após confirmação.")
            : result;
    }

    public OperationResult CompleteSale(
        IReadOnlyCollection<SaleLineRequest> lines,
        IReadOnlyCollection<PaymentRequest> payments,
        decimal saleDiscount,
        Guid? customerId,
        string? idempotencyKey = null,
        string? idempotencyRequestHash = null)
    {
        if (_openCashSession is null)
        {
            return OperationResult.Failure("Abra o caixa antes de registrar uma venda.");
        }
        if (lines.Count == 0)
        {
            return OperationResult.Failure("Adicione ao menos um produto à venda.");
        }
        if (lines.Any(line => line.Quantity <= 0 || line.Discount < 0))
        {
            return OperationResult.Failure("Quantidade e desconto dos itens devem ser válidos.");
        }
        if (saleDiscount < 0)
        {
            return OperationResult.Failure("O desconto da venda não pode ser negativo.");
        }
        if (customerId is not null && !_customers.Any(customer => customer.Id == customerId && customer.IsActive))
        {
            return OperationResult.Failure("Selecione um cliente ativo.");
        }

        var requestedLines = lines
            .GroupBy(line => line.ProductId)
            .Select(group => new SaleLineRequest(group.Key, group.Sum(line => line.Quantity), group.Sum(line => line.Discount)))
            .ToList();
        var saleProducts = new List<(Product Product, int Quantity, decimal Discount)>();
        foreach (var line in requestedLines)
        {
            var product = _products.FirstOrDefault(item => item.Id == line.ProductId && item.IsActive);
            if (product is null)
            {
                return OperationResult.Failure("Um produto da venda não está mais disponível.");
            }
            if (line.Quantity > product.StockQuantity)
            {
                return OperationResult.Failure($"Estoque insuficiente para {product.Name}. Disponível: {product.StockQuantity}.");
            }
            if (line.Discount > product.SalePrice * line.Quantity)
            {
                return OperationResult.Failure($"O desconto de {product.Name} excede o subtotal do item.");
            }
            if (line.Discount > 0 && !IsAdministrator)
            {
                return OperationResult.Failure("Somente um administrador pode autorizar desconto em item.");
            }
            saleProducts.Add((product, line.Quantity, line.Discount));
        }

        if (saleDiscount > 0 && !IsAdministrator)
        {
            return OperationResult.Failure("Somente um administrador pode autorizar desconto na venda.");
        }
        var subtotal = saleProducts.Sum(line => line.Product.SalePrice * line.Quantity);
        var itemDiscounts = saleProducts.Sum(line => line.Discount);
        if (itemDiscounts + saleDiscount > subtotal)
        {
            return OperationResult.Failure("O desconto total não pode exceder o subtotal da venda.");
        }
        var total = subtotal - itemDiscounts - saleDiscount;
        if (itemDiscounts + saleDiscount > subtotal * _maximumDiscountPercent / 100m)
        {
            return OperationResult.Failure(
                $"O desconto total excede o limite configurado de {_maximumDiscountPercent:0.##}%.");
        }
        if (payments.Count == 0 ||
            payments.Any(payment => !AllowedPaymentMethods.Contains(payment.Method, StringComparer.Ordinal) ||
                payment.Amount <= 0 || payment.ReceivedAmount < payment.Amount))
        {
            return OperationResult.Failure("Informe pagamentos válidos e suficientes para a venda.");
        }
        if (payments.Sum(payment => payment.Amount) != total)
        {
            return OperationResult.Failure("A soma dos pagamentos deve corresponder ao total da venda.");
        }
        var paymentEntities = payments.Select(payment => new Payment
        {
            Method = payment.Method,
            Amount = payment.Amount,
            ReceivedAmount = payment.Method == "Dinheiro" ? payment.ReceivedAmount : payment.Amount,
            ChangeAmount = payment.Method == "Dinheiro" ? payment.ReceivedAmount - payment.Amount : 0
        }).ToArray();
        if (paymentEntities.Any(payment => payment.Method != "Dinheiro" && payment.ReceivedAmount != payment.Amount))
        {
            return OperationResult.Failure("O valor recebido em cartão, PIX ou outros meios deve corresponder ao valor alocado.");
        }

        var createdAt = DateTime.Now;
        var items = saleProducts.Select(line => new SaleItemWrite(
            line.Product.Id,
            line.Product.Name,
            line.Quantity,
            line.Product.SalePrice,
            line.Discount)).ToArray();
        var paymentMethod = paymentEntities.Select(payment => payment.Method).Distinct().Count() == 1
            ? paymentEntities[0].Method
            : "Misto";
        var persistedSale = _dataStore?.CompleteSale(
            _openCashSession,
            items,
            paymentEntities,
            subtotal,
            itemDiscounts + saleDiscount,
            total,
            customerId,
            _operatorName,
            createdAt,
            idempotencyKey,
            idempotencyRequestHash);
        if (persistedSale?.WasReplay == true)
        {
            return OperationResult.Success($"Venda #{persistedSale.Number} já havia sido registrada.", persistedSale.Id);
        }
        var saleNumber = persistedSale?.Number ?? (_sales.Count == 0 ? 1 : _sales.Max(sale => sale.Number) + 1);
        var saleId = persistedSale?.Id ?? Guid.NewGuid();
        foreach (var line in saleProducts)
        {
            line.Product.StockQuantity -= line.Quantity;
            _stockMovements.Insert(0, new StockMovement
            {
                ProductId = line.Product.Id,
                ProductName = line.Product.Name,
                Quantity = -line.Quantity,
                Type = "Venda",
                Reason = $"Venda #{saleNumber}",
                OperatorName = _operatorName,
                CreatedAt = createdAt
            });
        }
        _cashSales += paymentEntities.Where(payment => payment.Method == "Dinheiro").Sum(payment => payment.Amount);
        var sale = new SaleRecord(
            saleNumber,
            total,
            paymentMethod,
            createdAt,
            Id: saleId,
            CashSessionId: _openCashSession.Id,
            CustomerId: customerId,
            OperatorName: _operatorName,
            Subtotal: subtotal,
            Discount: itemDiscounts + saleDiscount,
            AmountReceived: paymentEntities.Sum(payment => payment.ReceivedAmount),
            Items: saleProducts.Select(line => new SaleItemRecord(
                line.Product.Id,
                line.Product.Name,
                line.Quantity,
                line.Product.SalePrice,
                line.Discount,
                line.Product.SalePrice * line.Quantity - line.Discount)).ToArray(),
            Payments: paymentEntities.Select(payment => new PaymentRecord(
                payment.Method,
                payment.Amount,
                payment.ReceivedAmount,
                payment.ChangeAmount)).ToArray());
        _sales.Add(sale);
        AddMemoryAudit("Conclusão de venda", "Sale", sale.Id.ToString(),
            $"Venda #{sale.Number} concluída. Total: {total:C2}.");
        var change = paymentEntities.Sum(payment => payment.ChangeAmount);
        return OperationResult.Success(
            $"Venda #{saleNumber} concluída. Total: {total:C2}; troco: {change:C2}.",
            saleId);
    }

    public OperationResult CancelSale(int saleNumber, string reason)
    {
        if (!IsAdministrator)
        {
            return OperationResult.Failure("Somente um administrador pode cancelar vendas.");
        }
        if (string.IsNullOrWhiteSpace(reason))
        {
            return OperationResult.Failure("Informe o motivo do cancelamento.");
        }
        var index = _sales.FindIndex(sale => sale.Number == saleNumber);
        if (index < 0 || _sales[index].Status != "Concluída")
        {
            return OperationResult.Failure("A venda não existe ou já foi cancelada.");
        }
        var sale = _sales[index];
        if (_openCashSession is null || sale.CashSessionId != _openCashSession.Id)
        {
            return OperationResult.Failure("Cancele a venda durante a sessão de caixa em que ela foi registrada.");
        }
        _dataStore?.CancelSale(sale.Id, reason.Trim(), _operatorName, DateTime.Now);
        foreach (var item in sale.Items ?? [])
        {
            var product = _products.SingleOrDefault(candidate => candidate.Id == item.ProductId);
            if (product is not null)
            {
                product.StockQuantity += item.Quantity;
                product.UpdatedAt = DateTime.Now;
            }
            _stockMovements.Insert(0, new StockMovement
            {
                ProductId = item.ProductId,
                ProductName = item.ProductName,
                Quantity = item.Quantity,
                Type = "Cancelamento",
                Reason = $"Estorno da venda #{sale.Number}: {reason.Trim()}",
                OperatorName = _operatorName,
                CreatedAt = DateTime.Now
            });
        }
        if (_openCashSession?.Id == sale.CashSessionId)
        {
            _cashSales -= (sale.Payments ?? []).Where(payment => payment.Method == "Dinheiro").Sum(payment => payment.Amount);
        }
        _sales[index] = sale with
        {
            Status = "Cancelada",
            CancelledAt = DateTime.Now,
            CancellationReason = reason.Trim()
        };
        AddMemoryAudit("Cancelamento de venda", "Sale", sale.Id.ToString(), $"Venda #{sale.Number} cancelada: {reason.Trim()}.");
        return OperationResult.Success($"Venda #{sale.Number} cancelada e estoque restituído.");
    }

    public void RecordAudit(AuditLog entry)
    {
        if (_dataStore is null)
        {
            _auditLogs.Insert(0, entry);
            return;
        }
        _dataStore.WriteAuditLog(entry);
        _auditLogs.Insert(0, entry);
    }

    private string? ValidateProduct(
        string name,
        string sku,
        string? barcode,
        decimal costPrice,
        decimal salePrice,
        int quantity,
        int minimumStock,
        Guid? categoryId,
        Guid? currentProductId)
    {
        if (name.Length == 0 || sku.Length == 0)
        {
            return "Informe o nome e o SKU do produto.";
        }
        if (_products.Any(product => product.Id != currentProductId &&
                product.Sku.Equals(sku, StringComparison.OrdinalIgnoreCase)))
        {
            return "Já existe um produto com esse SKU.";
        }
        if (barcode is not null && _products.Any(product => product.Id != currentProductId &&
                string.Equals(product.Barcode?.Trim(), barcode, StringComparison.OrdinalIgnoreCase)))
        {
            return "Já existe um produto com esse código de barras.";
        }
        if (costPrice < 0 || salePrice < 0 || quantity < 0 || minimumStock < 0)
        {
            return "Preço, custo e estoque não podem ser negativos.";
        }
        if (categoryId is not null && !_categories.Any(category => category.Id == categoryId))
        {
            return "Selecione uma categoria ativa.";
        }
        return null;
    }

    private void AddMemoryAudit(string action, string entityName, string entityId, string details)
    {
        var entry = new AuditLog
        {
            OperatorName = _operatorName,
            Action = action,
            EntityName = entityName,
            EntityId = entityId,
            Details = details,
            CreatedAt = DateTime.Now
        };
        _auditLogs.Insert(0, entry);
    }

    private static SaleRecord MapSale(StoredSale sale) => new(
        sale.Number,
        sale.Total,
        sale.PaymentMethod,
        sale.CreatedAt,
        sale.Id,
        sale.CashSessionId,
        sale.CustomerId,
        sale.OperatorName,
        sale.Subtotal,
        sale.Discount,
        sale.AmountReceived,
        sale.Status,
        sale.CancelledAt,
        sale.CancellationReason,
        sale.Items.Select(item => new SaleItemRecord(
            item.ProductId,
            item.ProductName,
            item.Quantity,
            item.UnitPrice,
            item.Discount,
            item.LineTotal)).ToArray(),
        sale.Payments.Select(payment => new PaymentRecord(
            payment.Method,
            payment.Amount,
            payment.ReceivedAmount,
            payment.ChangeAmount)).ToArray());

    private static void CopyProduct(Product source, Product target)
    {
        target.Name = source.Name;
        target.Description = source.Description;
        target.Sku = source.Sku;
        target.Barcode = source.Barcode;
        target.CategoryId = source.CategoryId;
        target.CostPrice = source.CostPrice;
        target.SalePrice = source.SalePrice;
        target.MinimumStock = source.MinimumStock;
        target.UpdatedAt = source.UpdatedAt;
    }
}
