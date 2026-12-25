namespace GestaoComercial.Core.Entities;

public sealed class StoreProfile
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string StoreName { get; set; } = "Papeleria Central";
    public string Document { get; set; } = "12.345.678/0001-00";
    public string Phone { get; set; } = "(11) 3333-4444";
    public string Address { get; set; } = "Rua das Flores, 120";
}
