using GestaoPro.Contracts.Dashboard;
using GestaoPro.Core.Entities;
using System.Globalization;

namespace GestaoPro.Application.Services;

public sealed class DashboardService
{
    public DashboardSnapshotDto GetDashboard(string storeName = "", string businessType = "")
    {
        return GetDashboard(storeName, businessType, [], []);
    }

    public DashboardSnapshotDto GetDashboard(
        string storeName,
        string businessType,
        IReadOnlyList<Product> products,
        IReadOnlyList<SaleRecord> sales)
    {
        var today = DateTime.Today;
        var completedSales = sales.Where(sale => sale.Status == "Concluída").ToList();
        var todaySales = completedSales.Where(sale => sale.CreatedAt.Date == today).ToList();
        var todayTotal = todaySales.Sum(sale => sale.Total);
        var lowStock = products.Where(product => product.IsActive && product.StockQuantity <= product.MinimumStock).ToList();
        var culture = CultureInfo.GetCultureInfo("pt-BR");
        return new DashboardSnapshotDto
        {
            StoreName = storeName,
            BusinessType = businessType,
            Period = $"Hoje · {today:dd/MM/yyyy}",
            Metrics =
            [
                new DashboardMetricDto { Label = "Vendas hoje", Value = todayTotal.ToString("C2", culture), Trend = todaySales.Count == 0 ? "Nenhuma venda registrada" : $"{todaySales.Count} venda(s) hoje", Accent = "Primary" },
                new DashboardMetricDto { Label = "Nº de vendas", Value = todaySales.Count.ToString(culture), Trend = todaySales.Count == 0 ? "Comece sua primeira venda" : "Vendas concluídas hoje", Accent = "Success" },
                new DashboardMetricDto { Label = "Ticket médio", Value = (todaySales.Count == 0 ? 0 : todayTotal / todaySales.Count).ToString("C2", culture), Trend = todaySales.Count == 0 ? "Sem vendas no período" : "Média por venda hoje", Accent = "Warning" },
                new DashboardMetricDto { Label = "Estoque baixo", Value = lowStock.Count == 1 ? "1 item" : $"{lowStock.Count} itens", Trend = lowStock.Count == 0 ? "Nenhum item abaixo do mínimo" : "Confira a página de estoque", Accent = "Danger" }
            ],
            SalesTrend = Enumerable.Range(0, 7)
                .Select(offset => today.AddDays(offset - 6))
                .Select(date => new DashboardSalePointDto
                {
                    Label = date.ToString("ddd dd/MM", culture),
                    Value = (double)completedSales.Where(sale => sale.CreatedAt.Date == date).Sum(sale => sale.Total)
                })
                .ToList(),
            BestSellers = completedSales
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
                .Take(5)
                .ToList(),
            LowStockProducts = lowStock.Select(product => new DashboardProductDto
            {
                Name = product.Name,
                Quantity = product.StockQuantity,
                Status = "Estoque baixo"
            }).ToList()
        };
    }
}
