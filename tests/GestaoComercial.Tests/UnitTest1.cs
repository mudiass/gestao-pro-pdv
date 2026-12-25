using GestaoComercial.Application.Models;

namespace GestaoComercial.Tests;

public class DashboardServiceTests
{
    [Fact]
    public void GetDashboard_ShouldReturnDashboardSnapshotWithData()
    {
        var service = new DashboardService();

        var dashboard = service.GetDashboard();

        Assert.NotNull(dashboard);
        Assert.Equal("Papeleria Central", dashboard.StoreName);
        Assert.NotEmpty(dashboard.Metrics);
        Assert.NotEmpty(dashboard.SalesTrend);
        Assert.NotEmpty(dashboard.BestSellers);
        Assert.NotEmpty(dashboard.LowStockProducts);
    }
}
