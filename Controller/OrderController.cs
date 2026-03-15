using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Diagnostics;
using System.Linq;
using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Caching.Memory;

namespace LogiTrack.Controller
{
    // DTOs for projection
    public class InventoryItemDto
    {
        public int ItemId { get; set; }
        public string Name { get; set; } = string.Empty;
        public int Quantity { get; set; }
        public string Location { get; set; } = string.Empty;
    }

    public class OrderDto
    {
        public int OrderId { get; set; }
        public string CustomerName { get; set; } = string.Empty;
        public DateTime DatePlaced { get; set; }
        public List<InventoryItemDto> Items { get; set; } = new();
    }
    [ApiController]
    [Route("api/[controller]")]
    public class OrderController : ControllerBase
    {
        private readonly LogiTrackContext _context;
        private readonly IMemoryCache _cache;

        public OrderController(LogiTrackContext context, IMemoryCache cache)
        {
            _context = context;
            _cache = cache;
        }

        // helpers to centralize common async queries
        private Task<Order?> GetOrderWithItemsAsync(int id)
            => _context.Orders.Include(o => o.Items).AsNoTracking().FirstOrDefaultAsync(o => o.OrderId == id);

        private Task<bool> OrderExistsAsync(int id)
            => _context.Orders.AnyAsync(o => o.OrderId == id);


        // GET: api/Order
        [HttpGet]
        public async Task<ActionResult<IEnumerable<Order>>> GetOrders()
        {
            // Paging parameters
            int page = 1, pageSize = 20;
            if (Request.Query.ContainsKey("page")) int.TryParse(Request.Query["page"], out page);
            if (Request.Query.ContainsKey("pageSize")) int.TryParse(Request.Query["pageSize"], out pageSize);
            page = page < 1 ? 1 : page;
            pageSize = pageSize < 1 ? 20 : pageSize;

            var stopwatch = Stopwatch.StartNew();
            string cacheKey = $"OrderList_{page}_{pageSize}";
            if (!_cache.TryGetValue(cacheKey, out List<OrderDto>? list))
            {
                var query = _context.Orders
                    .AsNoTracking()
                    .OrderByDescending(o => o.DatePlaced)
                    .Skip((page - 1) * pageSize)
                    .Take(pageSize)
                    .Select(o => new OrderDto
                    {
                        OrderId = o.OrderId,
                        CustomerName = o.CustomerName,
                        DatePlaced = o.DatePlaced,
                        Items = o.Items.Select(i => new InventoryItemDto
                        {
                            ItemId = i.ItemId,
                            Name = i.Name,
                            Quantity = i.Quantity,
                            Location = i.Location
                        }).ToList()
                    });
                list = await query.ToListAsync();
                var cacheEntryOptions = new MemoryCacheEntryOptions().SetSlidingExpiration(TimeSpan.FromSeconds(30));
                _cache.Set(cacheKey, list, cacheEntryOptions);
            }
            stopwatch.Stop();
            Response.Headers["X-ElapsedMilliseconds"] = stopwatch.ElapsedMilliseconds.ToString();
            Response.Headers["X-Page"] = page.ToString();
            Response.Headers["X-PageSize"] = pageSize.ToString();
            return Ok(list);
        }

        // GET: api/Order/5
        [HttpGet("{id}")]
        public async Task<ActionResult<OrderDto>> GetOrder(int id)
        {
            var stopwatch = Stopwatch.StartNew();
            string cacheKey = $"Order_{id}";
            if (!_cache.TryGetValue(cacheKey, out OrderDto? order))
            {
                order = await _context.Orders
                    .AsNoTracking()
                    .Where(o => o.OrderId == id)
                    .Select(o => new OrderDto
                    {
                        OrderId = o.OrderId,
                        CustomerName = o.CustomerName,
                        DatePlaced = o.DatePlaced,
                        Items = o.Items.Select(i => new InventoryItemDto
                        {
                            ItemId = i.ItemId,
                            Name = i.Name,
                            Quantity = i.Quantity,
                            Location = i.Location
                        }).ToList()
                    })
                    .FirstOrDefaultAsync();
                if (order != null)
                {
                    var cacheEntryOptions = new MemoryCacheEntryOptions().SetSlidingExpiration(TimeSpan.FromSeconds(30));
                    _cache.Set(cacheKey, order, cacheEntryOptions);
                }
            }
            stopwatch.Stop();
            Response.Headers["X-ElapsedMilliseconds"] = stopwatch.ElapsedMilliseconds.ToString();
            return order is null ? NotFound() : order;
        }

        // POST: api/Order
        [HttpPost]
        [Authorize(Roles = "Manager")]
        public async Task<ActionResult<Order>> CreateOrder(Order order)
        {
            _context.Orders.Add(order);
            await _context.SaveChangesAsync();
            return CreatedAtAction(nameof(GetOrder), new { id = order.OrderId }, order);
        }

        // PUT: api/Order/5
        [HttpPut("{id}")]
        [Authorize(Roles = "Manager")]
        public async Task<IActionResult> UpdateOrder(int id, Order order)
        {
            if (id != order.OrderId)
            {
                return BadRequest();
            }

            _context.Entry(order).State = EntityState.Modified;

            try
            {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateConcurrencyException)
            {
                if (!await OrderExistsAsync(id))
                {
                    return NotFound();
                }
                throw;
            }

            return NoContent();
        }

        // DELETE: api/Order/5
        [HttpDelete("{id}")]
        [Authorize(Roles = "Manager")]
        public async Task<IActionResult> DeleteOrder(int id)
        {
            var order = await _context.Orders.FindAsync(id);
            if (order == null)
            {
                return NotFound();
            }

            _context.Orders.Remove(order);
            await _context.SaveChangesAsync();

            return NoContent();
        }

        // ----------------------------------------------------------------
        // Nested item management (many-to-many)
        // ----------------------------------------------------------------

        // GET: api/Order/5/items
        [HttpGet("{orderId}/items")]
        public async Task<ActionResult<IEnumerable<InventoryItem>>> GetItemsForOrder(int orderId)
        {
            // Paging for items
            int page = 1, pageSize = 20;
            if (Request.Query.ContainsKey("page")) int.TryParse(Request.Query["page"], out page);
            if (Request.Query.ContainsKey("pageSize")) int.TryParse(Request.Query["pageSize"], out pageSize);
            page = page < 1 ? 1 : page;
            pageSize = pageSize < 1 ? 20 : pageSize;

            var stopwatch = Stopwatch.StartNew();
            string cacheKey = $"OrderItems_{orderId}_{page}_{pageSize}";
            if (!_cache.TryGetValue(cacheKey, out List<InventoryItemDto>? items))
            {
                items = await _context.Orders
                    .Where(o => o.OrderId == orderId)
                    .SelectMany(o => o.Items)
                    .AsNoTracking()
                    .OrderBy(i => i.ItemId)
                    .Skip((page - 1) * pageSize)
                    .Take(pageSize)
                    .Select(i => new InventoryItemDto
                    {
                        ItemId = i.ItemId,
                        Name = i.Name,
                        Quantity = i.Quantity,
                        Location = i.Location
                    })
                    .ToListAsync();
                var cacheEntryOptions = new MemoryCacheEntryOptions().SetSlidingExpiration(TimeSpan.FromSeconds(30));
                _cache.Set(cacheKey, items, cacheEntryOptions);
            }
            stopwatch.Stop();
            Response.Headers["X-ElapsedMilliseconds"] = stopwatch.ElapsedMilliseconds.ToString();
            Response.Headers["X-Page"] = page.ToString();
            Response.Headers["X-PageSize"] = pageSize.ToString();
            return Ok(items);
        }

        // POST: api/Order/5/items/{itemId}
        [HttpPost("{orderId}/items/{itemId}")]
        [Authorize(Roles = "Manager")]
        public async Task<IActionResult> AddItemToOrder(int orderId, int itemId)
        {
            // Batch add could be used for bulk operations
            var order = await _context.Orders.Include(o => o.Items).FirstOrDefaultAsync(o => o.OrderId == orderId);
            var item = await _context.InventoryItems.FindAsync(itemId);
            if (order == null || item == null)
            {
                return NotFound();
            }
            if (!order.Items.Any(i => i.ItemId == itemId))
            {
                order.Items.Add(item);
                await _context.SaveChangesAsync();
            }
            return NoContent();
        }

        // DELETE: api/Order/5/items/{itemId}
        [HttpDelete("{orderId}/items/{itemId}")]
        [Authorize(Roles = "Manager")]
        public async Task<IActionResult> RemoveItemFromOrder(int orderId, int itemId)
        {
            // Batch remove could be used for bulk operations
            var order = await _context.Orders.Include(o => o.Items).FirstOrDefaultAsync(o => o.OrderId == orderId);
            var item = await _context.InventoryItems.FindAsync(itemId);
            if (order == null || item == null)
            {
                return NotFound();
            }
            var itemToRemove = order.Items.FirstOrDefault(i => i.ItemId == itemId);
            if (itemToRemove != null)
            {
                order.Items.Remove(itemToRemove);
                await _context.SaveChangesAsync();
            }
            return NoContent();
        }
    }
}
