using FlashSale.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Text;

namespace FlashSale.Infrastructure.Persistence
{
    public class DevSeeder
    {
        public static readonly Guid TenantId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        public static readonly Guid ProductId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        public static readonly Guid SaleId = Guid.Parse("33333333-3333-3333-3333-333333333333");


        public static async Task SeedAsync(AppDbContext db)
        {
            if (await db.Tenants.AnyAsync(t => t.Id == TenantId)) return;

            db.Tenants.Add(new Tenant { Id = TenantId, Name = "Demo Store", ApiKeyHash = "dev-key-hash" });
            db.Products.Add(new Product
            {
                Id = ProductId,
                TenantId = TenantId,
                Name = "Limited Sneakers",
                Sku = "SNKR-001",
                RegularPrice = 200m
            });
            db.FlashSales.Add(new FlashSaleEvent
            {
                Id = SaleId,
                TenantId = TenantId,
                ProductId = ProductId,
                SalePrice = 99m,
                TotalStock = 100,
                MaxPerCustomer = 1,
                StartsAt = DateTime.UtcNow.AddDays(-1),
                EndsAt = DateTime.UtcNow.AddDays(30)
            });
            db.Inventories.Add(new SaleInventory
            {
                FlashSaleEventId = SaleId,
                TenantId = TenantId,
                Available = 100
            });

            await db.SaveChangesAsync();
        }
    }
}
