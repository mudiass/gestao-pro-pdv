using GestaoPro.Application.Services;
using GestaoPro.Core.Entities;

namespace GestaoPro.UnitTests;

public class DashboardServiceTests
{
    [Fact]
    public void GetDashboard_ShouldStartAtZeroAndUseRegisteredBusinessProfile()
    {
        var dashboard = new DashboardService().GetDashboard("Loja da Ana", "Loja de roupas");

        Assert.Equal("Loja da Ana", dashboard.StoreName);
        Assert.Equal("Loja de roupas", dashboard.BusinessType);
        Assert.Equal("R$ 0,00", dashboard.Metrics[0].Value);
        Assert.Equal("0", dashboard.Metrics[1].Value);
        Assert.Equal(7, dashboard.SalesTrend.Count);
        Assert.All(dashboard.SalesTrend, point => Assert.Equal(0d, point.Value));
        Assert.Empty(dashboard.BestSellers);
        Assert.Empty(dashboard.LowStockProducts);
    }

    [Fact]
    public void GetDashboard_ShouldCalculateSalesAndLowStockFromTheCurrentBusiness()
    {
        var products = new[]
        {
            new Product { Name = "Produto baixo", StockQuantity = 1, MinimumStock = 2 },
            new Product { Name = "Produto normal", StockQuantity = 5, MinimumStock = 1 }
        };
        var sales = new[]
        {
            new SaleRecord(1, 25m, "Dinheiro", DateTime.Today.AddHours(10)),
            new SaleRecord(2, 15m, "PIX", DateTime.Today.AddHours(11))
        };

        var dashboard = new DashboardService().GetDashboard("Loja", "Mercado", products, sales);

        Assert.Equal("R$ 40,00", dashboard.Metrics[0].Value);
        Assert.Equal("2", dashboard.Metrics[1].Value);
        Assert.Equal("R$ 20,00", dashboard.Metrics[2].Value);
        Assert.Equal("1 item", dashboard.Metrics[3].Value);
        Assert.Equal(40d, dashboard.SalesTrend[^1].Value);
        Assert.Single(dashboard.LowStockProducts);
        Assert.Equal("Produto baixo", dashboard.LowStockProducts[0].Name);
    }
}
