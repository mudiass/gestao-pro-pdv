namespace GestaoPro.Core.Entities;

public sealed class CashSession
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public decimal OpeningAmount { get; set; }
    public decimal ExpectedAmount { get; set; }
    public decimal? CountedAmount { get; set; }
    public decimal? Difference { get; set; }
    public string OperatorName { get; set; } = string.Empty;
    public DateTime OpenedAt { get; set; }
    public DateTime? ClosedAt { get; set; }
    public bool IsOpen { get; set; } = true;
}
