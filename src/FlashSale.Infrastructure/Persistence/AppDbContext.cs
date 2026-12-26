using FlashSale.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FlashSale.Infrastructure.Persistence;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<FlashSaleEvent> FlashSales => Set<FlashSaleEvent>();
    public DbSet<SaleInventory> Inventories => Set<SaleInventory>();
    public DbSet<Order> Orders => Set<Order>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Tenant>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200).IsRequired();
            e.Property(x => x.ApiKeyHash).HasMaxLength(128).IsRequired();
            e.HasIndex(x => x.ApiKeyHash).IsUnique();
        });

        b.Entity<Product>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200).IsRequired();
            e.Property(x => x.Sku).HasMaxLength(64).IsRequired();
            e.Property(x => x.RegularPrice).HasPrecision(18, 2);
            e.HasIndex(x => new { x.TenantId, x.Sku }).IsUnique();
        });

        b.Entity<FlashSaleEvent>(e =>
        {
            e.ToTable("flash_sales");
            e.Property(x => x.SalePrice).HasPrecision(18, 2);
            e.HasIndex(x => new { x.TenantId, x.StartsAt });
            e.HasOne(x => x.Product).WithMany().HasForeignKey(x => x.ProductId);
            e.HasOne(x => x.Inventory).WithOne()
                .HasForeignKey<SaleInventory>(i => i.FlashSaleEventId);
        });

        b.Entity<SaleInventory>(e =>
        {
            e.ToTable("sale_inventory", t =>
                t.HasCheckConstraint("ck_inventory_available_nonneg", "available >= 0"));
            e.HasKey(x => x.FlashSaleEventId);
            e.Property(x => x.Version).IsRowVersion();   // maps to Postgres xmin
        });

        b.Entity<Order>(e =>
        {
            e.ToTable("orders");
            e.Ignore(x => x.Total);                      // computed, not stored
            e.Property(x => x.ClientId).HasMaxLength(100).IsRequired();
            e.Property(x => x.UnitPrice).HasPrecision(18, 2);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(x => new { x.FlashSaleEventId, x.ClientId });
            e.HasIndex(x => new { x.TenantId, x.CreatedAt });
        });
    }
}