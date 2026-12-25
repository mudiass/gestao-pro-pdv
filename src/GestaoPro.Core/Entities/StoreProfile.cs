namespace GestaoPro.Core.Entities;

public sealed class StoreProfile
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string StoreName { get; set; } = string.Empty;
    public string BusinessType { get; set; } = string.Empty;
    public string Document { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public decimal MaximumDiscountPercent { get; set; } = 10m;
}
