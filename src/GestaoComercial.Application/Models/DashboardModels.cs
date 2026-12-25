namespace GestaoComercial.Application.Models;

public sealed class DashboardMetric
{
    public string Label { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public string Trend { get; set; } = string.Empty;
    public string Accent { get; set; } = "Primary";
}

public sealed class DashboardSalePoint
{
    public string Label { get; set; } = string.Empty;
    public double Value { get; set; }
}

public sealed class DashboardProduct
{
    public string Name { get; set; } = string.Empty;
    public int Quantity { get; set; }
    public decimal Total { get; set; }
    public string Status { get; set; } = string.Empty;
}

public sealed class DashboardSnapshot
{
    public string StoreName { get; set; } = string.Empty;
    public string Period { get; set; } = string.Empty;
    public List<DashboardMetric> Metrics { get; set; } = [];
    public List<DashboardSalePoint> SalesTrend { get; set; } = [];
    public List<DashboardProduct> BestSellers { get; set; } = [];
    public List<DashboardProduct> LowStockProducts { get; set; } = [];
}

public sealed class DashboardService
{
    public DashboardSnapshot GetDashboard()
    {
        return new DashboardSnapshot
        {
            StoreName = "Papeleria Central",
            Period = "Hoje · 14/11/2026",
            Metrics =
            [
                new DashboardMetric { Label = "Vendas hoje", Value = "R$ 9.840,00", Trend = "+12,4%", Accent = "Primary" },
                new DashboardMetric { Label = "Nº de vendas", Value = "128", Trend = "+8,1%", Accent = "Success" },
                new DashboardMetric { Label = "Ticket médio", Value = "R$ 77,02", Trend = "+3,6%", Accent = "Warning" },
                new DashboardMetric { Label = "Estoque baixo", Value = "07 itens", Trend = "3 urgentes", Accent = "Danger" }
            ],
            SalesTrend =
            [
                new DashboardSalePoint { Label = "Seg", Value = 64 },
                new DashboardSalePoint { Label = "Ter", Value = 88 },
                new DashboardSalePoint { Label = "Qua", Value = 72 },
                new DashboardSalePoint { Label = "Qui", Value = 108 },
                new DashboardSalePoint { Label = "Sex", Value = 126 },
                new DashboardSalePoint { Label = "Sáb", Value = 96 },
                new DashboardSalePoint { Label = "Dom", Value = 58 }
            ],
            BestSellers =
            [
                new DashboardProduct { Name = "Caderno universitário A4", Quantity = 42, Total = 1287.50m, Status = "Bom" },
                new DashboardProduct { Name = "Caneta azul gel", Quantity = 29, Total = 974.00m, Status = "Elevado" },
                new DashboardProduct { Name = "Papel sulfite 500 folhas", Quantity = 17, Total = 861.00m, Status = "Bom" },
                new DashboardProduct { Name = "Marcador permanente", Quantity = 15, Total = 712.50m, Status = "Novo" }
            ],
            LowStockProducts =
            [
                new DashboardProduct { Name = "Tinta para caneta", Quantity = 4, Total = 95.00m, Status = "Baixo" },
                new DashboardProduct { Name = "Fita isolante", Quantity = 3, Total = 42.50m, Status = "Crítico" },
                new DashboardProduct { Name = "Papel cartão A3", Quantity = 2, Total = 60.00m, Status = "Baixo" },
                new DashboardProduct { Name = "Grampeador mini", Quantity = 1, Total = 48.00m, Status = "Crítico" }
            ]
        };
    }
}
