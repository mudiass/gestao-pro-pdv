using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Data.Common;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Data;
using System.Windows.Input;
using GestaoPro.Application.Abstractions;
using GestaoPro.Application.Services;
using GestaoPro.Contracts.Dashboard;
using GestaoPro.Core.Entities;
using Microsoft.EntityFrameworkCore;

namespace GestaoPro.Desktop.ViewModels;

public sealed class MainViewModel : ObservableViewModel
{
    private readonly StoreOperationsService _store;
    private object _currentPage = null!;
    private string _currentTitle = "Dashboard";

    public StoreProfile StoreProfile { get; }
    public string OwnerName { get; }
    public string Username { get; }
    public string Role { get; }
    public bool IsAdministrator => Role == "Administrador";
    public DashboardPageViewModel DashboardPage { get; }
    public ProductsPageViewModel ProductsPage { get; }
    public InventoryPageViewModel InventoryPage { get; }
    public PointOfSalePageViewModel PointOfSalePage { get; }
    public CashPageViewModel CashPage { get; }
    public CustomersPageViewModel CustomersPage { get; }
    public ReportsPageViewModel ReportsPage { get; }
    public SettingsPageViewModel SettingsPage { get; }
    public ICommand NavigateCommand { get; }

    public object CurrentPage
    {
        get => _currentPage;
        private set => SetProperty(ref _currentPage, value);
    }

    public string CurrentTitle
    {
        get => _currentTitle;
        private set => SetProperty(ref _currentTitle, value);
    }

    public string CashStatus => _store.CashIsOpen ? "Caixa aberto" : "Caixa fechado";

    public MainViewModel(
        StoreProfile storeProfile,
        string ownerName,
        string username,
        string role,
        AuthenticationService authentication,
        IStoreDataStore dataStore,
        StoreProfileService profileService,
        ApiDesktopSession? apiSession,
        Func<bool> confirmRestore,
        Func<bool> confirmCancelSale)
    {
        StoreProfile = storeProfile;
        OwnerName = ownerName;
        Username = username;
        Role = role;
        _store = new StoreOperationsService(dataStore, username, role, storeProfile.MaximumDiscountPercent);
        DashboardPage = new DashboardPageViewModel(new DashboardService(), storeProfile, _store, username, role, Navigate);
        ProductsPage = new ProductsPageViewModel(_store, RefreshData);
        InventoryPage = new InventoryPageViewModel(_store, RefreshData);
        PointOfSalePage = new PointOfSalePageViewModel(_store, RefreshData);
        CashPage = new CashPageViewModel(_store, RefreshData);
        CustomersPage = new CustomersPageViewModel(_store, RefreshData);
        ReportsPage = new ReportsPageViewModel(_store, role, RefreshData, confirmCancelSale);
        SettingsPage = new SettingsPageViewModel(
            storeProfile,
            profileService,
            dataStore,
            _store,
            authentication,
            username,
            role,
            apiSession,
            confirmRestore,
            ProfileUpdated);
        NavigateCommand = new RelayCommand(parameter => Navigate(parameter?.ToString() ?? "Dashboard"));
        Navigate("Dashboard");
    }

    private void Navigate(string page)
    {
        if (!IsAdministrator && page == "Configurações")
        {
            page = "PDV";
        }
        CurrentPage = page switch
        {
            "PDV" => PointOfSalePage,
            "Produtos" => ProductsPage,
            "Estoque" => InventoryPage,
            "Clientes" => CustomersPage,
            "Caixa" => CashPage,
            "Relatórios" => ReportsPage,
            "Configurações" => SettingsPage,
            _ => DashboardPage
        };
        CurrentTitle = page switch
        {
            "PDV" => "PDV / Nova venda",
            "Produtos" => "Produtos",
            "Estoque" => "Estoque",
            "Clientes" => "Clientes",
            "Caixa" => "Caixa",
            "Relatórios" => "Relatórios",
            "Configurações" => "Configurações",
            _ => "Dashboard"
        };
        OnPropertyChanged(nameof(CashStatus));
    }

    private void RefreshData()
    {
        ProductsPage.RefreshProducts();
        InventoryPage.RefreshProducts();
        PointOfSalePage.RefreshProducts();
        PointOfSalePage.RefreshCustomers();
        CashPage.RefreshState();
        CustomersPage.RefreshCustomers();
        ReportsPage.RefreshData();
        DashboardPage.RefreshData();
        OnPropertyChanged(nameof(CashStatus));
    }

    private void ProfileUpdated()
    {
        OnPropertyChanged(nameof(StoreProfile));
        RefreshData();
    }
}

public sealed class DashboardPageViewModel : ObservableViewModel
{
    private readonly DashboardService _dashboardService;
    private readonly StoreProfile _storeProfile;
    private readonly StoreOperationsService _store;
    private readonly string _username;
    private readonly string _role;
    public DashboardSnapshotDto Dashboard { get; private set; }
    public ICommand NewSaleCommand { get; }
    public ICommand AddProductCommand { get; }
    public ICommand OpenCashCommand { get; }

    public DashboardPageViewModel(
        DashboardService dashboardService,
        StoreProfile storeProfile,
        StoreOperationsService store,
        string username,
        string role,
        Action<string> navigate)
    {
        _dashboardService = dashboardService;
        _storeProfile = storeProfile;
        _store = store;
        _username = username;
        _role = role;
        Dashboard = BuildDashboard();
        NewSaleCommand = new RelayCommand(_ => navigate("PDV"));
        AddProductCommand = new RelayCommand(_ => navigate("Produtos"));
        OpenCashCommand = new RelayCommand(_ => navigate("Caixa"));
    }

    public void RefreshData()
    {
        Dashboard = BuildDashboard();
        OnPropertyChanged(nameof(Dashboard));
    }

    private DashboardSnapshotDto BuildDashboard()
    {
        var sales = _role == "Administrador"
            ? _store.Sales
            : _store.Sales.Where(sale => sale.OperatorName == _username).ToArray();
        return _dashboardService.GetDashboard(_storeProfile.StoreName, _storeProfile.BusinessType, _store.Products, sales);
    }
}

public sealed class ProductsPageViewModel : ObservableViewModel
{
    private readonly StoreOperationsService _store;
    private readonly Action _refreshData;
    private string _name = string.Empty;
    private string _description = string.Empty;
    private string _sku = string.Empty;
    private string _barcode = string.Empty;
    private string _costPrice = "0,00";
    private string _salePrice = "0,00";
    private string _stockQuantity = "0";
    private string _minimumStock = "0";
    private string _categoryName = string.Empty;
    private Guid? _categoryId;
    private string _searchText = string.Empty;
    private Product? _selectedProduct;
    private string _feedback = string.Empty;

    public ObservableCollection<Product> Products { get; } = [];
    public ObservableCollection<Category> Categories { get; } = [];
    public ICommand AddProductCommand { get; }
    public ICommand UpdateProductCommand { get; }
    public ICommand ToggleProductStatusCommand { get; }
    public ICommand AddCategoryCommand { get; }

    public string Description { get => _description; set => SetProperty(ref _description, value); }
    public string Name { get => _name; set => SetProperty(ref _name, value); }
    public string Sku { get => _sku; set => SetProperty(ref _sku, value); }
    public string Barcode { get => _barcode; set => SetProperty(ref _barcode, value); }
    public string CostPrice { get => _costPrice; set => SetProperty(ref _costPrice, value); }
    public string SalePrice { get => _salePrice; set => SetProperty(ref _salePrice, value); }
    public string StockQuantity { get => _stockQuantity; set => SetProperty(ref _stockQuantity, value); }
    public string MinimumStock { get => _minimumStock; set => SetProperty(ref _minimumStock, value); }
    public Guid? CategoryId { get => _categoryId; set => SetProperty(ref _categoryId, value); }
    public string CategoryName { get => _categoryName; set => SetProperty(ref _categoryName, value); }
    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value))
            {
                RefreshProducts();
            }
        }
    }
    public Product? SelectedProduct
    {
        get => _selectedProduct;
        set
        {
            if (SetProperty(ref _selectedProduct, value) && value is not null)
            {
                LoadProduct(value);
            }
        }
    }
    public bool IsAdministrator => _store.IsAdministrator;
    public string Feedback { get => _feedback; private set => SetProperty(ref _feedback, value); }

    public ProductsPageViewModel(StoreOperationsService store, Action refreshData)
    {
        _store = store;
        _refreshData = refreshData;
        AddProductCommand = new RelayCommand(_ => AddProduct());
        UpdateProductCommand = new RelayCommand(_ => UpdateProduct());
        ToggleProductStatusCommand = new RelayCommand(_ => ToggleProductStatus());
        AddCategoryCommand = new RelayCommand(_ => AddCategory());
        foreach (var category in store.Categories)
        {
            Categories.Add(category);
        }
        RefreshProducts();
    }

    public void RefreshProducts()
    {
        var selectedId = _selectedProduct?.Id;
        var search = SearchText.Trim();
        Products.Clear();
        foreach (var product in _store.Products.Where(product =>
                     search.Length == 0 ||
                     product.Name.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                     product.Sku.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                     (product.Barcode?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false)))
        {
            product.CategoryName = _store.Categories.FirstOrDefault(category => category.Id == product.CategoryId)?.Name ?? string.Empty;
            Products.Add(product);
        }
        _selectedProduct = Products.FirstOrDefault(product => product.Id == selectedId);
        OnPropertyChanged(nameof(SelectedProduct));
    }

    private void AddProduct()
    {
        if (!TryParseMoney(CostPrice, out var cost) ||
            !TryParseMoney(SalePrice, out var price) ||
            !int.TryParse(StockQuantity, NumberStyles.Integer, CultureInfo.CurrentCulture, out var stock) ||
            !int.TryParse(MinimumStock, NumberStyles.Integer, CultureInfo.CurrentCulture, out var minimumStock))
        {
            Feedback = "Confira os valores de custo, preço e estoque.";
            return;
        }

        OperationResult result;
        try
        {
            result = _store.AddProduct(Name, Sku, Barcode, cost, price, stock, minimumStock, Description, CategoryId);
        }
        catch (Exception exception) when (IsPersistenceError(exception))
        {
            Feedback = $"Não foi possível salvar o produto: {exception.Message}";
            return;
        }
        Feedback = result.Message;
        if (!result.Succeeded)
        {
            return;
        }

        Name = string.Empty;
        Description = string.Empty;
        Sku = string.Empty;
        Barcode = string.Empty;
        CostPrice = "0,00";
        SalePrice = "0,00";
        StockQuantity = "0";
        MinimumStock = "0";
        CategoryId = null;
        _refreshData();
    }

    private void UpdateProduct()
    {
        if (SelectedProduct is null ||
            !ProductsPageViewModel.TryParseMoney(CostPrice, out var cost) ||
            !ProductsPageViewModel.TryParseMoney(SalePrice, out var price) ||
            !int.TryParse(MinimumStock, NumberStyles.Integer, CultureInfo.CurrentCulture, out var minimumStock))
        {
            Feedback = "Selecione um produto e confira custo, preço e estoque mínimo.";
            return;
        }
        var updated = new Product
        {
            Id = SelectedProduct.Id,
            Name = Name,
            Description = Description,
            Sku = Sku,
            Barcode = Barcode,
            CategoryId = CategoryId,
            CostPrice = cost,
            SalePrice = price,
            MinimumStock = minimumStock
        };
        try
        {
            var result = _store.UpdateProduct(updated);
            Feedback = result.Message;
            if (result.Succeeded)
            {
                _refreshData();
            }
        }
        catch (Exception exception) when (IsPersistenceError(exception))
        {
            Feedback = $"Não foi possível atualizar o produto: {exception.Message}";
        }
    }

    private void ToggleProductStatus()
    {
        if (SelectedProduct is null)
        {
            Feedback = "Selecione um produto.";
            return;
        }
        try
        {
            var result = _store.SetProductActive(SelectedProduct.Id, !SelectedProduct.IsActive);
            Feedback = result.Message;
            if (result.Succeeded)
            {
                _refreshData();
            }
        }
        catch (Exception exception) when (IsPersistenceError(exception))
        {
            Feedback = $"Não foi possível alterar o status do produto: {exception.Message}";
        }
    }

    private void AddCategory()
    {
        try
        {
            var result = _store.AddCategory(CategoryName);
            Feedback = result.Message;
            if (result.Succeeded)
            {
                CategoryName = string.Empty;
                Categories.Clear();
                foreach (var category in _store.Categories)
                {
                    Categories.Add(category);
                }
            }
        }
        catch (Exception exception) when (IsPersistenceError(exception))
        {
            Feedback = $"Não foi possível cadastrar a categoria: {exception.Message}";
        }
    }

    private void LoadProduct(Product product)
    {
        Name = product.Name;
        Description = product.Description;
        Sku = product.Sku;
        Barcode = product.Barcode ?? string.Empty;
        CostPrice = product.CostPrice.ToString("0.00", CultureInfo.CurrentCulture);
        SalePrice = product.SalePrice.ToString("0.00", CultureInfo.CurrentCulture);
        StockQuantity = product.StockQuantity.ToString(CultureInfo.CurrentCulture);
        MinimumStock = product.MinimumStock.ToString(CultureInfo.CurrentCulture);
        CategoryId = product.CategoryId;
    }

    internal static bool TryParseMoney(string value, out decimal amount)
    {
        return decimal.TryParse(value, NumberStyles.Number, CultureInfo.CurrentCulture, out amount);
    }
}

public sealed class InventoryPageViewModel : ObservableViewModel
{
    private readonly StoreOperationsService _store;
    private readonly Action _refreshData;
    private Product? _selectedProduct;
    private string _quantity = "1";
    private string _reason = string.Empty;
    private string _observation = string.Empty;
    private string _movementType = "Entrada";
    private string _feedback = string.Empty;

    public ObservableCollection<Product> Products { get; } = [];
    public ObservableCollection<StockMovement> Movements { get; } = [];
    public IReadOnlyList<string> MovementTypes { get; } = ["Entrada", "Saída"];
    public ICommand AdjustStockCommand { get; }
    public bool IsAdministrator => _store.IsAdministrator;

    public Product? SelectedProduct { get => _selectedProduct; set => SetProperty(ref _selectedProduct, value); }
    public string Quantity { get => _quantity; set => SetProperty(ref _quantity, value); }
    public string Reason { get => _reason; set => SetProperty(ref _reason, value); }
    public string Observation { get => _observation; set => SetProperty(ref _observation, value); }
    public string MovementType { get => _movementType; set => SetProperty(ref _movementType, value); }
    public string Feedback { get => _feedback; private set => SetProperty(ref _feedback, value); }

    public InventoryPageViewModel(StoreOperationsService store, Action refreshData)
    {
        _store = store;
        _refreshData = refreshData;
        AdjustStockCommand = new RelayCommand(_ => AdjustStock());
        RefreshProducts();
    }

    public void RefreshProducts()
    {
        var selectedId = SelectedProduct?.Id;
        Products.Clear();
        foreach (var product in _store.Products)
        {
            Products.Add(product);
        }
        Movements.Clear();
        foreach (var movement in _store.StockMovements)
        {
            Movements.Add(movement);
        }
        SelectedProduct = Products.FirstOrDefault(product => product.Id == selectedId) ?? Products.FirstOrDefault();
    }

    private void AdjustStock()
    {
        if (SelectedProduct is null ||
            !int.TryParse(Quantity, NumberStyles.Integer, CultureInfo.CurrentCulture, out var quantity))
        {
            Feedback = "Selecione um produto e informe uma quantidade válida.";
            return;
        }

        OperationResult result;
        try
        {
            result = _store.AdjustStock(SelectedProduct.Id, quantity, MovementType == "Entrada", Reason, Observation);
        }
        catch (Exception exception) when (IsPersistenceError(exception))
        {
            Feedback = $"Não foi possível registrar a movimentação: {exception.Message}";
            return;
        }
        Feedback = result.Message;
        if (result.Succeeded)
        {
            Reason = string.Empty;
            Observation = string.Empty;
            _refreshData();
        }
    }
}

public sealed class PointOfSalePageViewModel : ObservableViewModel
{
    private readonly StoreOperationsService _store;
    private readonly Action _refreshData;
    private Product? _selectedProduct;
    private CartLineViewModel? _selectedLine;
    private string _quantity = "1";
    private string _amountReceived = "0,00";
    private string _paymentMethod = "Dinheiro";
    private string _paymentAmount = "0,00";
    private string _saleDiscount = "0,00";
    private string _searchText = string.Empty;
    private string _scannedBarcode = string.Empty;
    private string _feedback = string.Empty;
    private Customer? _selectedCustomer;
    private PaymentLineViewModel? _selectedPayment;

    public ObservableCollection<Product> Products { get; } = [];
    public ObservableCollection<CartLineViewModel> Cart { get; } = [];
    public ObservableCollection<PaymentLineViewModel> Payments { get; } = [];
    public ObservableCollection<Customer> Customers { get; } = [];
    public IReadOnlyList<string> PaymentMethods { get; } = ["Dinheiro", "Cartão de débito", "Cartão de crédito", "PIX", "Outros"];
    public ICommand AddToCartCommand { get; }
    public ICommand RemoveFromCartCommand { get; }
    public ICommand ClearCartCommand { get; }
    public ICommand ChangeQuantityCommand { get; }
    public ICommand AddPaymentCommand { get; }
    public ICommand RemovePaymentCommand { get; }
    public ICommand CompleteSaleCommand { get; }
    public ICommand ProcessBarcodeCommand { get; }

    public Product? SelectedProduct { get => _selectedProduct; set => SetProperty(ref _selectedProduct, value); }
    public CartLineViewModel? SelectedLine { get => _selectedLine; set => SetProperty(ref _selectedLine, value); }
    public PaymentLineViewModel? SelectedPayment { get => _selectedPayment; set => SetProperty(ref _selectedPayment, value); }
    public Customer? SelectedCustomer { get => _selectedCustomer; set => SetProperty(ref _selectedCustomer, value); }
    public string Quantity { get => _quantity; set => SetProperty(ref _quantity, value); }
    public string ScannedBarcode { get => _scannedBarcode; set => SetProperty(ref _scannedBarcode, value); }
    public string AmountReceived { get => _amountReceived; set => SetProperty(ref _amountReceived, value); }
    public string PaymentAmount { get => _paymentAmount; set => SetProperty(ref _paymentAmount, value); }
    public string SaleDiscount
    {
        get => _saleDiscount;
        set
        {
            if (SetProperty(ref _saleDiscount, value))
            {
                OnPropertyChanged(nameof(Total));
                OnPropertyChanged(nameof(RemainingPayment));
            }
        }
    }
    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value))
            {
                RefreshProducts();
            }
        }
    }
    public string PaymentMethod
    {
        get => _paymentMethod;
        set
        {
            if (SetProperty(ref _paymentMethod, value))
            {
                OnPropertyChanged(nameof(AmountReceivedEnabled));
                OnPropertyChanged(nameof(PaymentInstructions));
            }
        }
    }
    public bool AmountReceivedEnabled => PaymentMethod == "Dinheiro";
    public string PaymentInstructions => PaymentMethod switch
    {
        "Cartão de crédito" => "Passe o cartão na maquininha e confirme a aprovação antes de concluir a venda.",
        "PIX" => "Confirme o recebimento no aplicativo bancário antes de concluir a venda.",
        _ => "Informe o valor recebido em dinheiro."
    };
    public decimal Total =>
        Cart.Sum(line => line.LineTotal) -
        (ProductsPageViewModel.TryParseMoney(SaleDiscount, out var discount) ? discount : 0);
    public decimal RemainingPayment => Math.Max(0, Total - Payments.Sum(payment => payment.Amount));
    public bool IsAdministrator => _store.IsAdministrator;
    public string Feedback { get => _feedback; private set => SetProperty(ref _feedback, value); }

    public PointOfSalePageViewModel(StoreOperationsService store, Action refreshData)
    {
        _store = store;
        _refreshData = refreshData;
        AddToCartCommand = new RelayCommand(_ => AddToCart());
        RemoveFromCartCommand = new RelayCommand(_ => RemoveFromCart());
        ClearCartCommand = new RelayCommand(_ => ClearCart());
        ChangeQuantityCommand = new RelayCommand(parameter =>
        {
            if (int.TryParse(parameter?.ToString(), out var amount))
            {
                ChangeSelectedQuantity(amount);
            }
        });
        AddPaymentCommand = new RelayCommand(_ => AddPayment());
        RemovePaymentCommand = new RelayCommand(_ => RemovePayment());
        CompleteSaleCommand = new RelayCommand(_ => CompleteSale());
        ProcessBarcodeCommand = new RelayCommand(_ => ProcessScannedBarcode());
        Cart.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(Total));
            OnPropertyChanged(nameof(RemainingPayment));
        };
        Payments.CollectionChanged += (_, _) => OnPropertyChanged(nameof(RemainingPayment));
        RefreshCustomers();
        RefreshProducts();
    }

    public void RefreshProducts()
    {
        var selectedId = SelectedProduct?.Id;
        Products.Clear();
        foreach (var product in _store.SearchActiveProducts(SearchText))
        {
            Products.Add(product);
        }
        SelectedProduct = Products.FirstOrDefault(product => product.Id == selectedId) ?? Products.FirstOrDefault();
    }

    public void RefreshCustomers()
    {
        var selectedId = SelectedCustomer?.Id;
        Customers.Clear();
        foreach (var customer in _store.Customers.Where(customer => customer.IsActive).OrderBy(customer => customer.Name))
        {
            Customers.Add(customer);
        }
        SelectedCustomer = Customers.FirstOrDefault(customer => customer.Id == selectedId);
    }

    private void AddToCart()
    {
        if (!_store.CashIsOpen)
        {
            Feedback = "Abra o caixa antes de iniciar uma venda.";
            return;
        }

        if (SelectedProduct is null ||
            !int.TryParse(Quantity, NumberStyles.Integer, CultureInfo.CurrentCulture, out var quantity) ||
            quantity <= 0)
        {
            Feedback = "Selecione um produto e informe uma quantidade válida.";
            return;
        }

        AddProductToCart(SelectedProduct, quantity);
    }

    private void ProcessScannedBarcode()
    {
        var barcode = ScannedBarcode.Trim();
        ScannedBarcode = string.Empty;
        if (!_store.CashIsOpen)
        {
            Feedback = "Abra o caixa antes de iniciar uma venda.";
            return;
        }

        if (barcode.Length == 0)
        {
            Feedback = "O leitor não enviou um código de barras.";
            return;
        }

        var product = _store.FindActiveProductByBarcode(barcode);
        if (product is null)
        {
            Feedback = $"Nenhum produto ativo encontrado para o código {barcode}. Cadastre o código de barras no produto.";
            return;
        }

        SelectedProduct = product;
        AddProductToCart(product, 1);
    }

    private void AddProductToCart(Product product, int quantity)
    {
        if (!_store.CashIsOpen)
        {
            Feedback = "Abra o caixa antes de iniciar uma venda.";
            return;
        }

        var inCart = Cart.Where(line => line.Product.Id == product.Id).Sum(line => line.Quantity);
        if (inCart + quantity > product.StockQuantity)
        {
            Feedback = $"Estoque insuficiente para {product.Name}. Disponível: {Math.Max(0, product.StockQuantity - inCart)}.";
            return;
        }

        var existingLine = Cart.FirstOrDefault(line => line.Product.Id == product.Id);
        if (existingLine is null)
        {
            var line = new CartLineViewModel(product, quantity);
            line.PropertyChanged += (_, _) =>
            {
                OnPropertyChanged(nameof(Total));
                OnPropertyChanged(nameof(RemainingPayment));
            };
            Cart.Add(line);
        }
        else
        {
            existingLine.Quantity += quantity;
        }

        Quantity = "1";
        Feedback = $"{product.Name} adicionado ao carrinho. Quantidade: {inCart + quantity}.";
        OnPropertyChanged(nameof(Total));
    }

    private void RemoveFromCart()
    {
        if (SelectedLine is null)
        {
            Feedback = "Selecione um item do carrinho para remover.";
            return;
        }

        Cart.Remove(SelectedLine);
        SelectedLine = null;
        OnPropertyChanged(nameof(Total));
    }

    private void ClearCart()
    {
        Cart.Clear();
        Payments.Clear();
        SaleDiscount = "0,00";
        SelectedCustomer = null;
        OnPropertyChanged(nameof(Total));
    }

    private void ChangeSelectedQuantity(int amount)
    {
        if (SelectedLine is null)
        {
            Feedback = "Selecione um item do carrinho.";
            return;
        }
        var updatedQuantity = SelectedLine.Quantity + amount;
        if (updatedQuantity <= 0)
        {
            RemoveFromCart();
            return;
        }
        var quantityElsewhere = Cart
            .Where(line => line.Product.Id == SelectedLine.Product.Id && !ReferenceEquals(line, SelectedLine))
            .Sum(line => line.Quantity);
        if (quantityElsewhere + updatedQuantity > SelectedLine.Product.StockQuantity)
        {
            Feedback = $"Estoque insuficiente para {SelectedLine.Product.Name}. Disponível: {SelectedLine.Product.StockQuantity - quantityElsewhere}.";
            return;
        }
        SelectedLine.Quantity = updatedQuantity;
        OnPropertyChanged(nameof(Total));
        OnPropertyChanged(nameof(RemainingPayment));
    }

    private void AddPayment()
    {
        if (!ProductsPageViewModel.TryParseMoney(PaymentAmount, out var amount) || amount <= 0)
        {
            Feedback = "Informe um valor de pagamento maior que zero.";
            return;
        }
        if (amount > RemainingPayment)
        {
            Feedback = "O pagamento não pode exceder o valor restante da venda.";
            return;
        }
        if (PaymentMethod == "Dinheiro")
        {
            if (!ProductsPageViewModel.TryParseMoney(AmountReceived, out var received) || received < amount)
            {
                Feedback = "O valor recebido em dinheiro deve cobrir a parcela informada.";
                return;
            }
        }
        Payments.Add(new PaymentLineViewModel(
            PaymentMethod,
            amount,
            PaymentMethod == "Dinheiro" && ProductsPageViewModel.TryParseMoney(AmountReceived, out var cashReceived)
                ? cashReceived
                : amount));
        PaymentAmount = RemainingPayment.ToString("0.00", CultureInfo.CurrentCulture);
        AmountReceived = "0,00";
        Feedback = "Pagamento adicionado.";
    }

    private void RemovePayment()
    {
        if (SelectedPayment is null)
        {
            Feedback = "Selecione um pagamento para remover.";
            return;
        }
        Payments.Remove(SelectedPayment);
        SelectedPayment = null;
        PaymentAmount = RemainingPayment.ToString("0.00", CultureInfo.CurrentCulture);
    }

    private void CompleteSale()
    {
        if (!ProductsPageViewModel.TryParseMoney(SaleDiscount, out var discount) || discount < 0)
        {
            Feedback = "Informe um desconto total válido.";
            return;
        }

        var payments = Payments.Select(payment =>
            new PaymentRequest(payment.Method, payment.Amount, payment.ReceivedAmount)).ToList();
        if (payments.Count == 0 && Total > 0)
        {
            if (!ProductsPageViewModel.TryParseMoney(AmountReceived, out var received))
            {
                Feedback = "Informe um valor recebido válido.";
                return;
            }
            payments.Add(new PaymentRequest(PaymentMethod, Total, received));
        }
        OperationResult result;
        try
        {
            result = _store.CompleteSale(
                Cart.Select(line => new SaleLineRequest(line.Product.Id, line.Quantity, line.Discount)).ToArray(),
                payments,
                discount,
                SelectedCustomer?.Id);
        }
        catch (Exception exception) when (IsPersistenceError(exception))
        {
            Feedback = $"Não foi possível concluir a venda: {exception.Message}";
            return;
        }
        Feedback = result.Message;
        if (!result.Succeeded)
        {
            return;
        }

        ClearCart();
        AmountReceived = "0,00";
        PaymentAmount = "0,00";
        OnPropertyChanged(nameof(Total));
        _refreshData();
    }
}

public sealed class CartLineViewModel : ObservableViewModel
{
    private int _quantity;
    private decimal _discount;

    public Product Product { get; }
    public int Quantity
    {
        get => _quantity;
        set
        {
            if (SetProperty(ref _quantity, value))
            {
                OnPropertyChanged(nameof(LineTotal));
            }
        }
    }
    public decimal Discount
    {
        get => _discount;
        set
        {
            if (SetProperty(ref _discount, value))
            {
                OnPropertyChanged(nameof(LineTotal));
            }
        }
    }
    public decimal LineTotal => Product.SalePrice * Quantity - Discount;

    public CartLineViewModel(Product product, int quantity)
    {
        Product = product;
        _quantity = quantity;
    }
}

public sealed record PaymentLineViewModel(string Method, decimal Amount, decimal ReceivedAmount)
{
    public decimal ChangeAmount => Method == "Dinheiro" ? ReceivedAmount - Amount : 0;
}

public sealed class CashPageViewModel : ObservableViewModel
{
    private readonly StoreOperationsService _store;
    private readonly Action _refreshData;
    private string _openingAmount = "0,00";
    private string _countedAmount = "0,00";
    private string _movementAmount = "0,00";
    private string _movementReason = string.Empty;
    private string _movementType = "Suprimento";
    private string _feedback = string.Empty;

    public ICommand OpenCashCommand { get; }
    public ICommand CloseCashCommand { get; }
    public ICommand AddMovementCommand { get; }
    public ObservableCollection<CashMovement> Movements { get; } = [];
    public ObservableCollection<CashSession> Sessions { get; } = [];
    public IReadOnlyList<string> MovementTypes { get; } = ["Suprimento", "Sangria"];
    public bool IsOpen => _store.CashIsOpen;
    public string ExpectedCash => _store.ExpectedCash.ToString("C2", CultureInfo.CurrentCulture);
    public string OpeningAmount { get => _openingAmount; set => SetProperty(ref _openingAmount, value); }
    public string CountedAmount { get => _countedAmount; set => SetProperty(ref _countedAmount, value); }
    public string MovementAmount { get => _movementAmount; set => SetProperty(ref _movementAmount, value); }
    public string MovementReason { get => _movementReason; set => SetProperty(ref _movementReason, value); }
    public string MovementType { get => _movementType; set => SetProperty(ref _movementType, value); }
    public string Feedback { get => _feedback; private set => SetProperty(ref _feedback, value); }
    public string CashStateLabel => IsOpen ? "Status do caixa: aberto" : "Status do caixa: fechado";
    public string ExpectedCashLabel => $"Valor esperado: {ExpectedCash}";

    public CashPageViewModel(StoreOperationsService store, Action refreshData)
    {
        _store = store;
        _refreshData = refreshData;
        OpenCashCommand = new RelayCommand(_ => OpenCash());
        CloseCashCommand = new RelayCommand(_ => CloseCash());
        AddMovementCommand = new RelayCommand(_ => AddMovement());
        RefreshState();
    }

    public void RefreshState()
    {
        OnPropertyChanged(nameof(IsOpen));
        OnPropertyChanged(nameof(ExpectedCash));
        OnPropertyChanged(nameof(CashStateLabel));
        OnPropertyChanged(nameof(ExpectedCashLabel));
        Movements.Clear();
        foreach (var movement in _store.CashMovements.Where(movement =>
                     _store.IsAdministrator || movement.OperatorName == _store.OperatorName))
        {
            Movements.Add(movement);
        }
        Sessions.Clear();
        foreach (var session in _store.CashSessions.Where(session =>
                     _store.IsAdministrator || session.OperatorName == _store.OperatorName))
        {
            Sessions.Add(session);
        }
    }

    private void OpenCash()
    {
        if (!ProductsPageViewModel.TryParseMoney(OpeningAmount, out var amount))
        {
            Feedback = "Informe um saldo inicial válido.";
            return;
        }

        OperationResult result;
        try
        {
            result = _store.OpenCash(amount);
        }
        catch (Exception exception) when (IsPersistenceError(exception))
        {
            Feedback = $"Não foi possível abrir o caixa: {exception.Message}";
            return;
        }
        Feedback = result.Message;
        if (result.Succeeded)
        {
            _refreshData();
            RefreshState();
        }
    }

    private void CloseCash()
    {
        if (!ProductsPageViewModel.TryParseMoney(CountedAmount, out var amount))
        {
            Feedback = "Informe o valor contado.";
            return;
        }

        OperationResult result;
        try
        {
            result = _store.CloseCash(amount);
        }
        catch (Exception exception) when (IsPersistenceError(exception))
        {
            Feedback = $"Não foi possível fechar o caixa: {exception.Message}";
            return;
        }
        Feedback = result.Message;
        if (result.Succeeded)
        {
            _refreshData();
            RefreshState();
        }
    }

    private void AddMovement()
    {
        if (!ProductsPageViewModel.TryParseMoney(MovementAmount, out var amount))
        {
            Feedback = "Informe um valor de movimentação válido.";
            return;
        }
        try
        {
            var result = _store.AddCashMovement(MovementType, amount, MovementReason);
            Feedback = result.Message;
            if (result.Succeeded)
            {
                MovementAmount = "0,00";
                MovementReason = string.Empty;
                _refreshData();
            }
        }
        catch (Exception exception) when (IsPersistenceError(exception))
        {
            Feedback = $"Não foi possível registrar a movimentação do caixa: {exception.Message}";
        }
    }
}

public sealed class CustomersPageViewModel : ObservableViewModel
{
    private readonly StoreOperationsService _store;
    private readonly Action _refreshData;
    private string _name = string.Empty;
    private string _phone = string.Empty;
    private string _email = string.Empty;
    private string _document = string.Empty;
    private string _searchText = string.Empty;
    private Customer? _selectedCustomer;
    private string _feedback = string.Empty;

    public ObservableCollection<Customer> Customers { get; } = [];
    public ObservableCollection<SaleRecord> PurchaseHistory { get; } = [];
    public ICommand AddCustomerCommand { get; }
    public ICommand UpdateCustomerCommand { get; }
    public ICommand ToggleCustomerStatusCommand { get; }
    public ICommand NewCustomerCommand { get; }
    public bool IsAdministrator => _store.IsAdministrator;
    public string Name { get => _name; set => SetProperty(ref _name, value); }
    public string Phone { get => _phone; set => SetProperty(ref _phone, value); }
    public string Email { get => _email; set => SetProperty(ref _email, value); }
    public string Document { get => _document; set => SetProperty(ref _document, value); }
    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value))
            {
                RefreshCustomers();
            }
        }
    }
    public Customer? SelectedCustomer
    {
        get => _selectedCustomer;
        set
        {
            if (SetProperty(ref _selectedCustomer, value) && value is not null)
            {
                Name = value.Name;
                Phone = value.Phone;
                Email = value.Email;
                Document = value.Document;
                RefreshPurchaseHistory();
            }
        }
    }
    public string Feedback { get => _feedback; private set => SetProperty(ref _feedback, value); }

    public CustomersPageViewModel(StoreOperationsService store, Action refreshData)
    {
        _store = store;
        _refreshData = refreshData;
        AddCustomerCommand = new RelayCommand(_ => AddCustomer());
        UpdateCustomerCommand = new RelayCommand(_ => UpdateCustomer());
        ToggleCustomerStatusCommand = new RelayCommand(_ => ToggleCustomerStatus());
        NewCustomerCommand = new RelayCommand(_ => ClearForm());
        RefreshCustomers();
    }

    public void RefreshCustomers()
    {
        var selectedId = _selectedCustomer?.Id;
        var search = SearchText.Trim();
        Customers.Clear();
        foreach (var customer in _store.Customers.Where(customer =>
                     search.Length == 0 ||
                     customer.Name.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                     customer.Phone.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                     customer.Email.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                     customer.Document.Contains(search, StringComparison.OrdinalIgnoreCase)))
        {
            Customers.Add(customer);
        }
        _selectedCustomer = Customers.FirstOrDefault(customer => customer.Id == selectedId);
        OnPropertyChanged(nameof(SelectedCustomer));
        RefreshPurchaseHistory();
    }

    private void AddCustomer()
    {
        OperationResult result;
        try
        {
            result = _store.AddCustomer(Name, Phone, Email, Document);
        }
        catch (Exception exception) when (IsPersistenceError(exception))
        {
            Feedback = $"Não foi possível salvar o cliente: {exception.Message}";
            return;
        }
        Feedback = result.Message;
        if (!result.Succeeded)
        {
            return;
        }
        Name = string.Empty;
        Phone = string.Empty;
        Email = string.Empty;
        Document = string.Empty;
        _refreshData();
        ClearForm();
    }

    private void UpdateCustomer()
    {
        if (SelectedCustomer is null)
        {
            Feedback = "Selecione um cliente para editar.";
            return;
        }
        try
        {
            var result = _store.UpdateCustomer(new Customer
            {
                Id = SelectedCustomer.Id,
                Name = Name,
                Phone = Phone,
                Email = Email,
                Document = Document
            });
            Feedback = result.Message;
            if (result.Succeeded)
            {
                _refreshData();
            }
        }
        catch (Exception exception) when (IsPersistenceError(exception))
        {
            Feedback = $"Não foi possível atualizar o cliente: {exception.Message}";
        }
    }

    private void ToggleCustomerStatus()
    {
        if (SelectedCustomer is null)
        {
            Feedback = "Selecione um cliente.";
            return;
        }
        try
        {
            var result = _store.SetCustomerActive(SelectedCustomer.Id, !SelectedCustomer.IsActive);
            Feedback = result.Message;
            if (result.Succeeded)
            {
                _refreshData();
            }
        }
        catch (Exception exception) when (IsPersistenceError(exception))
        {
            Feedback = $"Não foi possível alterar o status do cliente: {exception.Message}";
        }
    }

    private void ClearForm()
    {
        _selectedCustomer = null;
        OnPropertyChanged(nameof(SelectedCustomer));
        Name = string.Empty;
        Phone = string.Empty;
        Email = string.Empty;
        Document = string.Empty;
        PurchaseHistory.Clear();
    }

    private void RefreshPurchaseHistory()
    {
        PurchaseHistory.Clear();
        if (SelectedCustomer is null)
        {
            return;
        }
        foreach (var sale in _store.Sales
                     .Where(sale => sale.CustomerId == SelectedCustomer.Id)
                     .OrderByDescending(sale => sale.CreatedAt))
        {
            PurchaseHistory.Add(sale);
        }
    }
}

public sealed class ReportsPageViewModel : ObservableViewModel
{
    private readonly StoreOperationsService _store;
    private readonly Action _refreshData;
    private readonly Func<bool> _confirmCancelSale;
    private readonly string _role;
    private readonly string _operatorName;
    private string _exportPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        "GestaoPro",
        "relatorio-vendas.csv");
    private string _reportType = "Vendas";
    private DateTime? _startDate;
    private DateTime? _endDate;
    private string _cancellationReason = string.Empty;
    private SaleRecord? _selectedSale;
    private string _feedback = string.Empty;

    public ObservableCollection<SaleRecord> Sales { get; } = [];
    public ObservableCollection<StockMovement> Movements { get; } = [];
    public ObservableCollection<Product> Products { get; } = [];
    public ObservableCollection<CashSession> CashSessions { get; } = [];
    public ObservableCollection<AuditLog> AuditLogs { get; } = [];
    public ObservableCollection<DashboardProductDto> BestSellingProducts { get; } = [];
    public IReadOnlyList<string> ReportTypes { get; }
    public ICommand ExportSalesCommand { get; }
    public ICommand CancelSaleCommand { get; }
    public bool IsAdministrator => _role == "Administrador";
    public SaleRecord? SelectedSale { get => _selectedSale; set => SetProperty(ref _selectedSale, value); }
    public string CancellationReason { get => _cancellationReason; set => SetProperty(ref _cancellationReason, value); }
    public decimal SalesTotal => Sales.Where(sale => sale.Status == "Concluída").Sum(sale => sale.Total);
    public int SalesCount => Sales.Count(sale => sale.Status == "Concluída");
    public string PeriodLabel => $"Período: {StartDate?.ToString("dd/MM/yyyy") ?? "início"} a {EndDate?.ToString("dd/MM/yyyy") ?? "hoje"}";
    public string ExportPath { get => _exportPath; set => SetProperty(ref _exportPath, value); }
    public string ReportType
    {
        get => _reportType;
        set
        {
            if (SetProperty(ref _reportType, value))
            {
                RefreshData();
            }
        }
    }
    public DateTime? StartDate
    {
        get => _startDate;
        set
        {
            if (SetProperty(ref _startDate, value))
            {
                RefreshData();
            }
        }
    }
    public DateTime? EndDate
    {
        get => _endDate;
        set
        {
            if (SetProperty(ref _endDate, value))
            {
                RefreshData();
            }
        }
    }
    public string Feedback { get => _feedback; private set => SetProperty(ref _feedback, value); }

    public ReportsPageViewModel(StoreOperationsService store, string role, Action refreshData, Func<bool> confirmCancelSale)
    {
        _store = store;
        _refreshData = refreshData;
        _confirmCancelSale = confirmCancelSale;
        _role = role;
        _operatorName = store.OperatorName;
        ReportTypes = role == "Administrador"
            ? ["Vendas", "Produtos mais vendidos", "Posição do estoque", "Movimentações de estoque", "Fechamentos de caixa", "Auditoria"]
            : ["Vendas"];
        ExportSalesCommand = new RelayCommand(_ => ExportSales());
        CancelSaleCommand = new RelayCommand(_ => CancelSale());
        RefreshData();
    }

    public void RefreshData()
    {
        if (StartDate is not null && EndDate is not null && StartDate.Value.Date > EndDate.Value.Date)
        {
            Feedback = "A data inicial não pode ser posterior à data final.";
            return;
        }
        var start = StartDate?.Date;
        var endExclusive = EndDate?.Date.AddDays(1);
        var isAdministrator = _role == "Administrador";
        Sales.Clear();
        foreach (var sale in _store.Sales
                     .Where(sale => isAdministrator || sale.OperatorName == _operatorName)
                     .Where(sale => (!start.HasValue || sale.CreatedAt >= start.Value) &&
                         (!endExclusive.HasValue || sale.CreatedAt < endExclusive.Value))
                     .OrderByDescending(sale => sale.CreatedAt))
        {
            Sales.Add(sale);
        }
        BestSellingProducts.Clear();
        foreach (var product in Sales
                     .Where(sale => sale.Status == "Concluída")
                     .SelectMany(sale => sale.Items ?? [])
                     .GroupBy(item => item.ProductName)
                     .Select(group => new DashboardProductDto
                     {
                         Name = group.Key,
                         Quantity = group.Sum(item => item.Quantity),
                         Total = group.Sum(item => item.LineTotal)
                     })
                     .OrderByDescending(item => item.Quantity)
                     .ThenBy(item => item.Name)
                     .Take(20))
        {
            BestSellingProducts.Add(product);
        }
        Movements.Clear();
        foreach (var movement in _store.StockMovements.Where(movement =>
                     (!start.HasValue || movement.CreatedAt >= start.Value) &&
                     (!endExclusive.HasValue || movement.CreatedAt < endExclusive.Value)))
        {
            Movements.Add(movement);
        }
        Products.Clear();
        foreach (var product in _store.Products.OrderBy(product => product.Name))
        {
            Products.Add(product);
        }
        CashSessions.Clear();
        foreach (var session in _store.CashSessions.Where(session =>
                     (!start.HasValue || session.OpenedAt >= start.Value) &&
                     (!endExclusive.HasValue || session.OpenedAt < endExclusive.Value) &&
                     (isAdministrator || session.OperatorName == _operatorName)))
        {
            CashSessions.Add(session);
        }
        AuditLogs.Clear();
        foreach (var entry in _store.AuditLogs.Where(entry =>
                     (!start.HasValue || entry.CreatedAt >= start.Value) &&
                     (!endExclusive.HasValue || entry.CreatedAt < endExclusive.Value)))
        {
            AuditLogs.Add(entry);
        }
        OnPropertyChanged(nameof(SalesTotal));
        OnPropertyChanged(nameof(SalesCount));
        OnPropertyChanged(nameof(PeriodLabel));
        Feedback = string.Empty;
    }

    private void ExportSales()
    {
        if (string.IsNullOrWhiteSpace(ExportPath))
        {
            Feedback = "Informe onde salvar o arquivo CSV.";
            return;
        }

        try
        {
            var path = Path.GetFullPath(ExportPath.Trim());
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var rows = ReportType switch
            {
                "Produtos mais vendidos" => BuildBestSellersCsv(),
                "Posição do estoque" => BuildStockCsv(),
                "Movimentações de estoque" => BuildMovementsCsv(),
                "Fechamentos de caixa" => BuildCashSessionsCsv(),
                "Auditoria" => BuildAuditCsv(),
                _ => BuildSalesCsv()
            };
            File.WriteAllLines(path, rows, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            Feedback = $"Relatório exportado: {path}";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Feedback = $"Não foi possível exportar o relatório: {exception.Message}";
        }
    }

    private void CancelSale()
    {
        if (SelectedSale is null || SelectedSale.Status != "Concluída")
        {
            Feedback = "Selecione uma venda concluída.";
            return;
        }
        if (!_confirmCancelSale())
        {
            Feedback = "Cancelamento cancelado.";
            return;
        }
        try
        {
            var result = _store.CancelSale(SelectedSale.Number, CancellationReason);
            Feedback = result.Message;
            if (result.Succeeded)
            {
                CancellationReason = string.Empty;
                SelectedSale = null;
                _refreshData();
            }
        }
        catch (Exception exception) when (IsPersistenceError(exception))
        {
            Feedback = $"Não foi possível cancelar a venda: {exception.Message}";
        }
    }

    private static string EscapeCsv(string value) =>
        $"\"{value.Replace("\"", "\"\"")}\"";

    private List<string> BuildSalesCsv()
    {
        var rows = new List<string> { "Numero;Data;Operador;Status;Pagamento;Subtotal;Desconto;Total" };
        rows.AddRange(Sales.Select(sale =>
            $"{sale.Number};{sale.CreatedAt:yyyy-MM-dd HH:mm:ss};{EscapeCsv(sale.OperatorName)};{EscapeCsv(sale.Status)};{EscapeCsv(sale.PaymentMethod)};{sale.Subtotal.ToString(CultureInfo.InvariantCulture)};{sale.Discount.ToString(CultureInfo.InvariantCulture)};{sale.Total.ToString(CultureInfo.InvariantCulture)}"));
        return rows;
    }

    private List<string> BuildBestSellersCsv()
    {
        var rows = new List<string> { "Produto;Quantidade;Total" };
        rows.AddRange(Sales.Where(sale => sale.Status == "Concluída")
            .SelectMany(sale => sale.Items ?? [])
            .GroupBy(item => item.ProductName)
            .Select(group => new
            {
                Name = group.Key,
                Quantity = group.Sum(item => item.Quantity),
                Total = group.Sum(item => item.LineTotal)
            })
            .OrderByDescending(item => item.Quantity)
            .Select(item => $"{EscapeCsv(item.Name)};{item.Quantity};{item.Total.ToString(CultureInfo.InvariantCulture)}"));
        return rows;
    }

    private List<string> BuildStockCsv()
    {
        var rows = new List<string> { "SKU;Produto;Categoria;Estoque;Estoque minimo;Status;Preco" };
        rows.AddRange(Products.Select(product =>
        {
            var category = _store.Categories.FirstOrDefault(item => item.Id == product.CategoryId)?.Name ?? string.Empty;
            var status = product.StockQuantity <= product.MinimumStock ? "Estoque baixo" : "Normal";
            return $"{EscapeCsv(product.Sku)};{EscapeCsv(product.Name)};{EscapeCsv(category)};{product.StockQuantity};{product.MinimumStock};{status};{product.SalePrice.ToString(CultureInfo.InvariantCulture)}";
        }));
        return rows;
    }

    private List<string> BuildMovementsCsv()
    {
        var rows = new List<string> { "Data;Produto;Tipo;Quantidade;Motivo;Operador" };
        rows.AddRange(Movements.Select(item =>
            $"{item.CreatedAt:yyyy-MM-dd HH:mm:ss};{EscapeCsv(item.ProductName)};{EscapeCsv(item.Type)};{item.Quantity};{EscapeCsv(item.Reason)};{EscapeCsv(item.OperatorName)}"));
        return rows;
    }

    private List<string> BuildCashSessionsCsv()
    {
        var rows = new List<string> { "Abertura;Fechamento;Operador;Inicial;Esperado;Contado;Diferenca" };
        rows.AddRange(CashSessions.Select(item =>
            $"{item.OpenedAt:yyyy-MM-dd HH:mm:ss};{item.ClosedAt:yyyy-MM-dd HH:mm:ss};{EscapeCsv(item.OperatorName)};{item.OpeningAmount.ToString(CultureInfo.InvariantCulture)};{item.ExpectedAmount.ToString(CultureInfo.InvariantCulture)};{item.CountedAmount?.ToString(CultureInfo.InvariantCulture)};{item.Difference?.ToString(CultureInfo.InvariantCulture)}"));
        return rows;
    }

    private List<string> BuildAuditCsv()
    {
        var rows = new List<string> { "Data;Operador;Acao;Entidade;Id;Detalhes" };
        rows.AddRange(AuditLogs.Select(item =>
            $"{item.CreatedAt:yyyy-MM-dd HH:mm:ss};{EscapeCsv(item.OperatorName)};{EscapeCsv(item.Action)};{EscapeCsv(item.EntityName)};{EscapeCsv(item.EntityId)};{EscapeCsv(item.Details)}"));
        return rows;
    }
}

public sealed class SettingsPageViewModel : ObservableViewModel
{
    private readonly StoreProfile _profile;
    private readonly StoreProfileService _profileService;
    private readonly IStoreDataStore _dataStore;
    private readonly StoreOperationsService _store;
    private readonly AuthenticationService _authentication;
    private readonly ApiDesktopSession? _apiSession;
    private readonly string _username;
    private readonly string _role;
    private readonly Func<bool> _confirmRestore;
    private readonly Action _profileUpdated;
    private string _storeName;
    private string _businessType;
    private string _document;
    private string _phone;
    private string _address;
    private string _maximumDiscountPercent;
    private string _backupPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        "GestaoPro",
        $"backup-{DateTime.Now:yyyyMMdd-HHmmss}.db");
    private string _restorePath = string.Empty;
    private string _newUserName = string.Empty;
    private string _newUsername = string.Empty;
    private string _newUserPassword = string.Empty;
    private string _newUserRole = "Operador";
    private string _feedback = string.Empty;
    private string _recoveryCode = string.Empty;
    private StoreUserSummary? _selectedUser;

    public ICommand SaveProfileCommand { get; }
    public ICommand CreateBackupCommand { get; }
    public ICommand RestoreBackupCommand { get; }
    public ICommand CreateUserCommand { get; }
    public ICommand ToggleUserStatusCommand { get; }
    public ObservableCollection<StoreUserSummary> Users { get; } = [];
    public IReadOnlyList<string> UserRoles { get; } = ["Administrador", "Operador"];
    public bool IsAdministrator => _role == "Administrador";
    public string StoreName { get => _storeName; set => SetProperty(ref _storeName, value); }
    public string BusinessType { get => _businessType; set => SetProperty(ref _businessType, value); }
    public string Document { get => _document; set => SetProperty(ref _document, value); }
    public string Phone { get => _phone; set => SetProperty(ref _phone, value); }
    public string Address { get => _address; set => SetProperty(ref _address, value); }
    public string MaximumDiscountPercent { get => _maximumDiscountPercent; set => SetProperty(ref _maximumDiscountPercent, value); }
    public string BackupPath { get => _backupPath; set => SetProperty(ref _backupPath, value); }
    public string RestorePath { get => _restorePath; set => SetProperty(ref _restorePath, value); }
    public string NewUserName { get => _newUserName; set => SetProperty(ref _newUserName, value); }
    public string NewUsername { get => _newUsername; set => SetProperty(ref _newUsername, value); }
    public string NewUserPassword { get => _newUserPassword; set => SetProperty(ref _newUserPassword, value); }
    public string NewUserRole { get => _newUserRole; set => SetProperty(ref _newUserRole, value); }
    public StoreUserSummary? SelectedUser { get => _selectedUser; set => SetProperty(ref _selectedUser, value); }
    public string RecoveryCode { get => _recoveryCode; private set => SetProperty(ref _recoveryCode, value); }
    public string Feedback { get => _feedback; private set => SetProperty(ref _feedback, value); }

    public SettingsPageViewModel(
        StoreProfile profile,
        StoreProfileService profileService,
        IStoreDataStore dataStore,
        StoreOperationsService store,
        AuthenticationService authentication,
        string username,
        string role,
        ApiDesktopSession? apiSession,
        Func<bool> confirmRestore,
        Action profileUpdated)
    {
        _profile = profile;
        _profileService = profileService;
        _dataStore = dataStore;
        _store = store;
        _authentication = authentication;
        _apiSession = apiSession;
        _username = username;
        _role = role;
        _confirmRestore = confirmRestore;
        _profileUpdated = profileUpdated;
        _storeName = profile.StoreName;
        _businessType = profile.BusinessType;
        _document = profile.Document;
        _phone = profile.Phone;
        _address = profile.Address;
        _maximumDiscountPercent = profile.MaximumDiscountPercent.ToString("0.##", CultureInfo.CurrentCulture);
        SaveProfileCommand = new RelayCommand(_ => SaveProfile());
        CreateBackupCommand = new RelayCommand(_ => CreateBackup());
        RestoreBackupCommand = new RelayCommand(_ => RestoreBackup());
        CreateUserCommand = new RelayCommand(_ => CreateUser());
        ToggleUserStatusCommand = new RelayCommand(_ => ToggleUserStatus());
        RefreshUsers();
    }

    private void SaveProfile()
    {
        if (!decimal.TryParse(MaximumDiscountPercent, NumberStyles.Number, CultureInfo.CurrentCulture, out var maximumDiscountPercent))
        {
            Feedback = "Informe um limite de desconto entre 0% e 100%.";
            return;
        }
        try
        {
            var updated = new StoreProfile
            {
                Id = _profile.Id,
                StoreName = StoreName,
                BusinessType = BusinessType,
                Document = Document,
                Phone = Phone,
                Address = Address,
                MaximumDiscountPercent = maximumDiscountPercent
            };
            var result = _apiSession is null
                ? _profileService.Update(updated, _role)
                : _apiSession.UpdateProfile(updated);
            Feedback = result.Message;
            if (result.Succeeded)
            {
                _profile.StoreName = updated.StoreName;
                _profile.BusinessType = updated.BusinessType;
                _profile.Document = updated.Document;
                _profile.Phone = updated.Phone;
                _profile.Address = updated.Address;
                _profile.MaximumDiscountPercent = updated.MaximumDiscountPercent;
                _profileUpdated();
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Feedback = $"Não foi possível salvar as configurações: {exception.Message}";
        }
    }

    private void CreateBackup()
    {
        if (!IsAdministrator)
        {
            Feedback = "Somente um administrador pode criar backups.";
            return;
        }
        try
        {
            _dataStore.CreateBackup(BackupPath);
            Feedback = $"Backup criado: {Path.GetFullPath(BackupPath)}";
        }
        catch (Exception exception) when (IsPersistenceError(exception) || exception is ArgumentException or NotSupportedException)
        {
            Feedback = $"Não foi possível criar o backup: {exception.Message}";
        }
    }

    private void RestoreBackup()
    {
        if (!IsAdministrator)
        {
            Feedback = "Somente um administrador pode restaurar backups.";
            return;
        }
        if (string.IsNullOrWhiteSpace(RestorePath))
        {
            Feedback = "Informe o caminho do arquivo de backup.";
            return;
        }
        if (!_confirmRestore())
        {
            Feedback = "Restauração cancelada.";
            return;
        }

        try
        {
            var recoveryBackup = _dataStore.RestoreBackup(RestorePath);
            Feedback = $"Backup restaurado. Cópia automática do banco anterior: {recoveryBackup}. Feche e abra o aplicativo novamente para recarregar os dados.";
        }
        catch (Exception exception) when (IsPersistenceError(exception) || exception is ArgumentException or InvalidDataException)
        {
            Feedback = $"Não foi possível restaurar o backup: {exception.Message}";
        }
    }

    private void RefreshUsers()
    {
        Users.Clear();
        if (!IsAdministrator)
        {
            return;
        }
        var users = _apiSession is null
            ? _authentication.GetUsers(_role, _profile.Id)
            : _apiSession.GetUsers();
        foreach (var user in users)
        {
            Users.Add(user);
        }
    }

    private void CreateUser()
    {
        if (!IsAdministrator)
        {
            Feedback = "Somente um administrador pode gerenciar usuários.";
            return;
        }
        var result = _apiSession is null
            ? _authentication.CreateUser(
                _role,
                _profile.Id,
                NewUserName,
                NewUsername,
                NewUserPassword,
                NewUserRole)
            : _apiSession.CreateUser(
                NewUserName,
                NewUsername,
                NewUserPassword,
                NewUserRole);
        Feedback = result.Message;
        RecoveryCode = string.Empty;
        if (!result.Succeeded)
        {
            return;
        }

        RecoveryCode = result.RecoveryCode ?? string.Empty;
        try
        {
            _store.RecordAudit(new AuditLog
            {
                OperatorName = _username,
                Action = "Cadastro de usuário",
                EntityName = "UserAccount",
                EntityId = result.UserId.ToString(),
                Details = $"Usuário {result.Username} cadastrado com perfil {result.Role}.",
                CreatedAt = DateTime.Now
            });
        }
        catch (Exception exception) when (IsPersistenceError(exception))
        {
            Feedback = $"Usuário cadastrado, mas não foi possível registrar a auditoria: {exception.Message}";
        }
        NewUserName = string.Empty;
        NewUsername = string.Empty;
        NewUserPassword = string.Empty;
        RefreshUsers();
    }

    private void ToggleUserStatus()
    {
        if (!IsAdministrator || SelectedUser is null)
        {
            Feedback = "Selecione um usuário para alterar o status.";
            return;
        }
        var isActive = !SelectedUser.IsActive;
        var result = _apiSession is null
            ? _authentication.SetUserActive(_role, _profile.Id, SelectedUser.Id, isActive)
            : _apiSession.SetUserActive(SelectedUser.Id, isActive);
        Feedback = result.Message;
        if (!result.Succeeded)
        {
            return;
        }
        try
        {
            _store.RecordAudit(new AuditLog
            {
                OperatorName = _username,
                Action = isActive ? "Reativação de usuário" : "Inativação de usuário",
                EntityName = "UserAccount",
                EntityId = SelectedUser.Id.ToString(),
                Details = $"Usuário {SelectedUser.Username} {(isActive ? "reativado" : "inativado")}.",
                CreatedAt = DateTime.Now
            });
        }
        catch (Exception exception) when (IsPersistenceError(exception))
        {
            Feedback = $"Status alterado, mas não foi possível registrar a auditoria: {exception.Message}";
        }
        RefreshUsers();
    }
}

public abstract class ObservableViewModel : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    protected static bool IsPersistenceError(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or InvalidOperationException or DbException or DbUpdateException;
}

public sealed class RelayCommand : ICommand
{
    private readonly Action<object?> _execute;
    private readonly Predicate<object?>? _canExecute;

    public event EventHandler? CanExecuteChanged
    {
        add { }
        remove { }
    }

    public RelayCommand(Action<object?> execute, Predicate<object?>? canExecute = null)
    {
        _execute = execute;
        _canExecute = canExecute;
    }

    public bool CanExecute(object? parameter) => _canExecute?.Invoke(parameter) ?? true;
    public void Execute(object? parameter) => _execute(parameter);
}

public sealed class InverseBooleanConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value is bool boolean && !boolean;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value is bool boolean && !boolean;
    }
}
