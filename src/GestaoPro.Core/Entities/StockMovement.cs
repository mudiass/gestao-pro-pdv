namespace GestaoPro.Core.Entities;

public sealed class StockMovement
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public int Quantity { get; set; }
    public string Type { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public string OperatorName { get; set; } = string.Empty;
    public string Observation { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
}
