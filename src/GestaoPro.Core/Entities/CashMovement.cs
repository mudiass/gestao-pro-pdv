namespace GestaoPro.Core.Entities;

public sealed class CashMovement
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CashSessionId { get; set; }
    public string Type { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string OperatorName { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
}
