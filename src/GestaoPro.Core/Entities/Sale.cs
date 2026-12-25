namespace GestaoPro.Core.Entities;

public sealed class Sale
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public int Number { get; set; }
    public Guid CashSessionId { get; set; }
    public Guid? CustomerId { get; set; }
    public string OperatorName { get; set; } = string.Empty;
    public decimal Subtotal { get; set; }
    public decimal Discount { get; set; }
    public decimal Total { get; set; }
    public string PaymentMethod { get; set; } = string.Empty;
    public decimal AmountReceived { get; set; }
    public string Status { get; set; } = "Concluída";
    public string? IdempotencyKey { get; set; }
    public string? IdempotencyRequestHash { get; set; }
    public DateTime? CancelledAt { get; set; }
    public string CancellationReason { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public List<SaleItem> Items { get; set; } = [];
    public List<Payment> Payments { get; set; } = [];
}
