using FlashSale.Domain.Entities;
using FlashSale.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FlashSale.Api.Controllers;

[ApiController]
[Route("sales/{saleId:guid}/checkout")]
public class CheckoutController(AppDbContext db) : ControllerBase
{
    public record CheckoutRequest(int Quantity);

    // NAIVE on purpose: read, check, then write. Not safe under concurrency.
    [HttpPost("naive")]
    public async Task<IActionResult> Naive(
        Guid saleId,
        [FromHeader(Name = "X-Client-Id")] string clientId,
        CheckoutRequest req)
    {
        var sale = await db.FlashSales.AsNoTracking().FirstOrDefaultAsync(s => s.Id == saleId);
        if (sale is null) return NotFound();

        var now = DateTime.UtcNow;
        if (now < sale.StartsAt || now > sale.EndsAt)
            return Conflict(new { error = "Sale is not active" });

        if (req.Quantity < 1 || req.Quantity > sale.MaxPerCustomer)
            return BadRequest(new { error = "Invalid quantity" });

        // 1) read
        var available = await db.Inventories.AsNoTracking()
            .Where(i => i.FlashSaleEventId == saleId)
            .Select(i => i.Available)
            .FirstAsync();

        // 2) check
        if (available < req.Quantity)
            return Conflict(new { error = "Sold out" });

        // 3) write an absolute value computed from the stale read (lost-update bug)
        var newAvailable = available - req.Quantity;
        await db.Inventories
            .Where(i => i.FlashSaleEventId == saleId)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.Available, newAvailable));

        var order = new Order
        {
            TenantId = sale.TenantId,
            FlashSaleEventId = saleId,
            ClientId = clientId,
            Quantity = req.Quantity,
            UnitPrice = sale.SalePrice,
            Status = OrderStatus.Confirmed
        };
        db.Orders.Add(order);
        await db.SaveChangesAsync();

        return Created($"/orders/{order.Id}", new { order.Id, order.Total });
    }


    [HttpPost("atomic")]
    public async Task<IActionResult> Atomic(
    Guid saleId,
    [FromHeader(Name = "X-Client-Id")] string clientId,
    CheckoutRequest req)
    {
        var sale = await db.FlashSales.AsNoTracking().FirstOrDefaultAsync(s => s.Id == saleId);
        if (sale is null) return NotFound();

        var now = DateTime.UtcNow;
        if (now < sale.StartsAt || now > sale.EndsAt)
            return Conflict(new { error = "Sale is not active" });

        if (req.Quantity < 1 || req.Quantity > sale.MaxPerCustomer)
            return BadRequest(new { error = "Invalid quantity" });

        // One transaction: if the order insert fails, the stock decrement rolls back too.
        await using var tx = await db.Database.BeginTransactionAsync();

        var rows = await db.Inventories
            .Where(i => i.FlashSaleEventId == saleId && i.Available >= req.Quantity)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.Available, i => i.Available - req.Quantity));

        if (rows == 0) return Conflict(new { error = "Sold out" });   // tx rolls back on dispose

        var order = new Order
        {
            TenantId = sale.TenantId,
            FlashSaleEventId = saleId,
            ClientId = clientId,
            Quantity = req.Quantity,
            UnitPrice = sale.SalePrice,
            Status = OrderStatus.Confirmed
        };
        db.Orders.Add(order);
        await db.SaveChangesAsync();
        await tx.CommitAsync();

        return Created($"/orders/{order.Id}", new { order.Id, order.Total });
    }
    [HttpPost("pessimistic")]
    public async Task<IActionResult> Pessimistic(
    Guid saleId,
    [FromHeader(Name = "X-Client-Id")] string clientId,
    CheckoutRequest req)
    {
        var sale = await db.FlashSales.AsNoTracking().FirstOrDefaultAsync(s => s.Id == saleId);
        if (sale is null) return NotFound();

        var now = DateTime.UtcNow;
        if (now < sale.StartsAt || now > sale.EndsAt)
            return Conflict(new { error = "Sale is not active" });

        if (req.Quantity < 1 || req.Quantity > sale.MaxPerCustomer)
            return BadRequest(new { error = "Invalid quantity" });

        await using var tx = await db.Database.BeginTransactionAsync();

        // Lock the row: other transactions block here until we commit or roll back.
        var available = await db.Database
            .SqlQuery<int>($"SELECT available AS \"Value\" FROM sale_inventory WHERE flash_sale_event_id = {saleId} FOR UPDATE")
            .SingleAsync();

        if (available < req.Quantity) return Conflict(new { error = "Sold out" });   // rolls back, releases the lock

        await db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE sale_inventory SET available = available - {req.Quantity} WHERE flash_sale_event_id = {saleId}");

        var order = new Order
        {
            TenantId = sale.TenantId,
            FlashSaleEventId = saleId,
            ClientId = clientId,
            Quantity = req.Quantity,
            UnitPrice = sale.SalePrice,
            Status = OrderStatus.Confirmed
        };
        db.Orders.Add(order);
        await db.SaveChangesAsync();
        await tx.CommitAsync();

        return Created($"/orders/{order.Id}", new { order.Id, order.Total });
    }
    [HttpPost("optimistic")]
    public async Task<IActionResult> Optimistic(
    Guid saleId,
    [FromHeader(Name = "X-Client-Id")] string clientId,
    CheckoutRequest req)
    {
        var sale = await db.FlashSales.AsNoTracking().FirstOrDefaultAsync(s => s.Id == saleId);
        if (sale is null) return NotFound();

        var now = DateTime.UtcNow;
        if (now < sale.StartsAt || now > sale.EndsAt)
            return Conflict(new { error = "Sale is not active" });

        if (req.Quantity < 1 || req.Quantity > sale.MaxPerCustomer)
            return BadRequest(new { error = "Invalid quantity" });

        const int maxAttempts = 10;
        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            var inv = await db.Inventories.FirstAsync(i => i.FlashSaleEventId == saleId);
            if (inv.Available < req.Quantity) return Conflict(new { error = "Sold out" });

            inv.Available -= req.Quantity;

            var order = new Order
            {
                TenantId = sale.TenantId,
                FlashSaleEventId = saleId,
                ClientId = clientId,
                Quantity = req.Quantity,
                UnitPrice = sale.SalePrice,
                Status = OrderStatus.Confirmed
            };
            db.Orders.Add(order);

            try
            {
                // One SaveChanges = one transaction: stock update + order insert together.
                // The UPDATE carries WHERE xmin = <value we read>; 0 rows affected => exception.
                await db.SaveChangesAsync();
                return Created($"/orders/{order.Id}", new { order.Id, order.Total });
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();                         // discard stale state
                await Task.Delay(Random.Shared.Next(1, 5 * attempt)); // small jittered backoff
            }
        }

        return StatusCode(503, new { error = "Too much contention, please retry" });
    }
}