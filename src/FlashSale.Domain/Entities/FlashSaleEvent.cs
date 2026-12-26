namespace FlashSale.Domain.Entities;

public class FlashSaleEvent
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid TenantId { get; set; }
    public Guid ProductId { get; set; }
    public decimal SalePrice { get; set; }
    public int TotalStock { get; set; }
    public int MaxPerCustomer { get; set; } = 1;
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }

    public Product Product { get; set; } = default!;
    public SaleInventory Inventory { get; set; } = default!;
}