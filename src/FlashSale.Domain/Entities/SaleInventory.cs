namespace FlashSale.Domain.Entities;

public class SaleInventory
{
    public Guid FlashSaleEventId { get; set; }   // PK and FK (1:1)
    public Guid TenantId { get; set; }
    public int Available { get; set; }
    public uint Version { get; set; }            // used later for optimistic concurrency
}