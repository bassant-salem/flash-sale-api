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
}