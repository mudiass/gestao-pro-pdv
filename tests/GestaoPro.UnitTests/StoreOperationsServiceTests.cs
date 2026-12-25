using GestaoPro.Application.Services;

namespace GestaoPro.UnitTests;

public class StoreOperationsServiceTests
{
    [Fact]
    public void CompleteSale_WhenCashIsOpen_ShouldDecreaseStockAndUpdateExpectedCash()
    {
        var store = new StoreOperationsService();
        store.AddProduct("Caderno", "CAD-001", null, 10m, 20m, 22, 5);
        var product = store.Products[0];
        var openingAmount = 100m;
        var result = store.OpenCash(openingAmount);
        Assert.True(result.Succeeded);

        var sale = store.CompleteSale(
            [new SaleLineRequest(product.Id, 2)],
            100m,
            "Dinheiro");

        Assert.True(sale.Succeeded);
        Assert.Equal(20, product.StockQuantity);
        Assert.Equal(openingAmount + product.SalePrice * 2, store.ExpectedCash);
        Assert.Equal(1, store.SaleCount);
    }

    [Fact]
    public void CompleteSale_WhenAnItemHasInsufficientStock_ShouldNotPartiallyDecreaseStock()
    {
        var store = new StoreOperationsService();
        store.AddProduct("Caderno", "CAD-001", null, 10m, 20m, 22, 5);
        store.AddProduct("Papel", "PAP-001", null, 10m, 30m, 3, 5);
        var firstProduct = store.Products[0];
        var lowStockProduct = store.Products[1];
        store.OpenCash(0m);

        var sale = store.CompleteSale(
            [
                new SaleLineRequest(firstProduct.Id, 2),
                new SaleLineRequest(lowStockProduct.Id, lowStockProduct.StockQuantity + 1)
            ],
            1000m,
            "Dinheiro");

        Assert.False(sale.Succeeded);
        Assert.Equal(22, firstProduct.StockQuantity);
        Assert.Equal(3, lowStockProduct.StockQuantity);
        Assert.Equal(0, store.SaleCount);
    }

    [Fact]
    public void AddProduct_WhenSkuAlreadyExists_ShouldRejectDuplicate()
    {
        var store = new StoreOperationsService();
        store.AddProduct("Caderno", "CAD-001", null, 10m, 20m, 2, 0);

        var result = store.AddProduct("Outro caderno", "CAD-001", null, 1m, 2m, 1, 0);

        Assert.False(result.Succeeded);
        Assert.Contains("SKU", result.Message);
        Assert.Single(store.Products);
    }

    [Fact]
    public void FindActiveProductByBarcode_ShouldTrimInputAndMatchWithoutCaseSensitivity()
    {
        var store = new StoreOperationsService();
        store.AddProduct("Caderno", "CAD-001", "  AbC123  ", 10m, 20m, 2, 0);

        var product = store.FindActiveProductByBarcode(" abc123 ");

        Assert.NotNull(product);
        Assert.Equal("Caderno", product.Name);
        product.IsActive = false;
        Assert.Null(store.FindActiveProductByBarcode("ABC123"));
        Assert.Null(store.FindActiveProductByBarcode(string.Empty));
    }

    [Theory]
    [InlineData("Cartão de crédito")]
    [InlineData("PIX")]
    public void CompleteSale_WhenExternalPaymentSelected_ShouldRecordSaleWithoutAddingToCash(string paymentMethod)
    {
        var store = new StoreOperationsService();
        store.AddProduct("Produto", "PRO-001", null, 2m, 10m, 2, 0);
        store.OpenCash(50m);

        var sale = store.CompleteSale(
            [new SaleLineRequest(store.Products[0].Id, 1)],
            0m,
            paymentMethod);

        Assert.True(sale.Succeeded);
        Assert.Equal(50m, store.ExpectedCash);
        Assert.Equal(1, store.SaleCount);
        Assert.Contains("Registro feito após confirmação", sale.Message);
    }

    [Fact]
    public void CompleteSale_WhenPaymentsAreSplit_ShouldAddOnlyCashPaymentToExpectedCash()
    {
        var store = new StoreOperationsService();
        store.AddProduct("Produto", "PRO-002", null, 2m, 20m, 2, 0);
        store.OpenCash(50m);

        var sale = store.CompleteSale(
            [new SaleLineRequest(store.Products[0].Id, 1)],
            [
                new PaymentRequest("Dinheiro", 8m, 10m),
                new PaymentRequest("PIX", 12m, 12m)
            ],
            0m,
            null);

        Assert.True(sale.Succeeded);
        Assert.Equal(58m, store.ExpectedCash);
        Assert.Equal(2m, Assert.Single(store.Sales).Payments!.First().ChangeAmount);
    }

    [Fact]
    public void CompleteSale_WhenDiscountExceedsConfiguredLimit_ShouldRejectSale()
    {
        var store = new StoreOperationsService(null, "Admin", "Administrador", 10m);
        store.AddProduct("Produto", "PRO-003", null, 2m, 100m, 2, 0);
        store.OpenCash(0m);

        var sale = store.CompleteSale(
            [new SaleLineRequest(store.Products[0].Id, 1)],
            [new PaymentRequest("Dinheiro", 89m, 89m)],
            11m,
            null);

        Assert.False(sale.Succeeded);
        Assert.Equal(2, store.Products[0].StockQuantity);
        Assert.Empty(store.Sales);
    }

    [Fact]
    public void Operator_ShouldNotBeAllowedToRegisterProducts()
    {
        var store = new StoreOperationsService(null, "Operador", "Operador");

        var result = store.AddProduct("Produto", "PRO-004", null, 2m, 10m, 2, 0);

        Assert.False(result.Succeeded);
        Assert.Empty(store.Products);
    }

    [Fact]
    public void CancelSale_ShouldRestoreCashAndStockForCurrentCashSession()
    {
        var store = new StoreOperationsService();
        store.AddProduct("Produto", "PRO-005", null, 2m, 10m, 2, 0);
        store.OpenCash(50m);
        store.CompleteSale(
            [new SaleLineRequest(store.Products[0].Id, 1)],
            10m,
            "Dinheiro");

        var result = store.CancelSale(store.Sales[0].Number, "Venda duplicada");

        Assert.True(result.Succeeded);
        Assert.Equal(50m, store.ExpectedCash);
        Assert.Equal(2, store.Products[0].StockQuantity);
        Assert.Equal("Cancelada", store.Sales[0].Status);
    }

    [Fact]
    public void CompleteSale_WhenCashIsClosed_ShouldRejectSaleWithoutChangingStock()
    {
        var store = new StoreOperationsService();
        store.AddProduct("Caderno", "CAD-001", null, 10m, 20m, 22, 5);
        var product = store.Products[0];

        var result = store.CompleteSale(
            [new SaleLineRequest(product.Id, 1)],
            product.SalePrice,
            "Dinheiro");

        Assert.False(result.Succeeded);
        Assert.Equal(22, product.StockQuantity);
        Assert.Equal(0, store.SaleCount);
    }

    [Fact]
    public void NewStore_ShouldStartWithoutProductsOrSales()
    {
        var store = new StoreOperationsService();

        Assert.Empty(store.Products);
        Assert.Empty(store.Sales);
        Assert.Equal(0m, store.ExpectedCash);
    }
}
