namespace GestaoPro.Contracts.Dashboard;

public sealed class DashboardMetricDto
{
    public string Label { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public string Trend { get; set; } = string.Empty;
    public string Accent { get; set; } = "Primary";
}

public sealed class DashboardSalePointDto
{
    public string Label { get; set; } = string.Empty;
    public double Value { get; set; }
}

public sealed class DashboardProductDto
{
    public string Name { get; set; } = string.Empty;
    public int Quantity { get; set; }
    public decimal Total { get; set; }
    public string Status { get; set; } = string.Empty;
}

public sealed class DashboardSnapshotDto
{
    public string StoreName { get; set; } = string.Empty;
    public string BusinessType { get; set; } = string.Empty;
    public string Period { get; set; } = string.Empty;
    public List<DashboardMetricDto> Metrics { get; set; } = [];
    public List<DashboardSalePointDto> SalesTrend { get; set; } = [];
    public List<DashboardProductDto> BestSellers { get; set; } = [];
    public List<DashboardProductDto> LowStockProducts { get; set; } = [];
}
