using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace LogiTrack.Controller
{
    [ApiController]
    [Route("api/[controller]")]
    public class InventoryController : ControllerBase
    {
        private readonly LogiTrackContext _context;
        private readonly IMemoryCache _cache;

        public InventoryController(LogiTrackContext context, IMemoryCache cache)
        {
            _context = context;
            _cache = cache;
        }

        // helper queries
        private Task<InventoryItem?> GetItemAsync(int id)
            => _context.InventoryItems.FindAsync(id).AsTask();

        private Task<bool> ItemExistsAsync(int id)
            => _context.InventoryItems.AnyAsync(e => e.ItemId == id);

        // GET: api/Inventory
        [HttpGet]
        public async Task<ActionResult<IEnumerable<InventoryItem>>> GetInventory()
        {
            const string cacheKey = "InventoryList";
            if (!_cache.TryGetValue(cacheKey, out List<InventoryItem>? list))
            {
                list = await _context.InventoryItems
                    .Include(i => i.Orders)
                    .AsNoTracking()
                    .ToListAsync();
                var cacheEntryOptions = new MemoryCacheEntryOptions()
                    .SetSlidingExpiration(TimeSpan.FromSeconds(30));
                _cache.Set(cacheKey, list, cacheEntryOptions);
            }
            return list ?? new List<InventoryItem>();
        }

        // GET: api/Inventory/5
        [HttpGet("{id}")]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        public async Task<ActionResult<InventoryItem>> GetInventoryItem(int id)
        {
            string cacheKey = $"InventoryItem_{id}";
            if (!_cache.TryGetValue(cacheKey, out InventoryItem? item))
            {
                item = await _context.InventoryItems
                    .Include(i => i.Orders)
                    .AsNoTracking()
                    .FirstOrDefaultAsync(i => i.ItemId == id);
                if (item != null)
                {
                    var cacheEntryOptions = new MemoryCacheEntryOptions()
                        .SetSlidingExpiration(TimeSpan.FromSeconds(30));
                    _cache.Set(cacheKey, item, cacheEntryOptions);
                }
            }
            return item is null ? NotFound() : item;
        }

        // POST: api/Inventory
        [HttpPost]
        [Authorize(Roles = "Manager")]
        public async Task<ActionResult<InventoryItem>> CreateInventoryItem(InventoryItem item)
        {
            _context.InventoryItems.Add(item);
            await _context.SaveChangesAsync();
            // Invalidate cache
            _cache.Remove("InventoryList");
            _cache.Remove($"InventoryItem_{item.ItemId}");
            return CreatedAtAction(nameof(GetInventoryItem), new { id = item.ItemId }, item);
        }

        // PUT: api/Inventory/5
        [HttpPut("{id}")]
        [Authorize(Roles = "Manager")]
        public async Task<IActionResult> UpdateInventoryItem(int id, InventoryItem item)
        {
            if (id != item.ItemId)
            {
                return BadRequest();
            }

            _context.Entry(item).State = EntityState.Modified;
            try
            {
                await _context.SaveChangesAsync();
                // Invalidate cache
                _cache.Remove("InventoryList");
                _cache.Remove($"InventoryItem_{id}");
            }
            catch (DbUpdateConcurrencyException)
            {
                if (!await ItemExistsAsync(id))
                {
                    return NotFound();
                }
                throw;
            }
            return NoContent();
        }

        // DELETE: api/Inventory/5
        [HttpDelete("{id}")]
        [Authorize(Roles = "Manager")]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        public async Task<IActionResult> DeleteInventoryItem(int id)
        {
            var item = await GetItemAsync(id);
            if (item == null)
            {
                return NotFound();
            }

            _context.InventoryItems.Remove(item);
            await _context.SaveChangesAsync();
            // Invalidate cache
            _cache.Remove("InventoryList");
            _cache.Remove($"InventoryItem_{id}");
            return NoContent();
        }
    }
}
