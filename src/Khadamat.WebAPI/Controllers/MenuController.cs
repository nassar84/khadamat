using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using Khadamat.Infrastructure.Persistence;
using Khadamat.Domain.Entities;
using Khadamat.Application.Interfaces;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Processing;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Formats.Webp;

namespace Khadamat.WebAPI.Controllers;

[ApiController]
[Route("v1/services/{serviceId}/menu")]
public class MenuController : ControllerBase
{
    private readonly KhadamatDbContext _context;
    private readonly IImageStorageService _imageStorage;

    public MenuController(KhadamatDbContext context, IImageStorageService imageStorage)
    {
        _context = context;
        _imageStorage = imageStorage;
    }

    // ─────────────────────────────────────────────────────────────────────
    // GET — Public: get full menu with categories and items
    // ─────────────────────────────────────────────────────────────────────
    [HttpGet]
    public async Task<IActionResult> GetMenu(int serviceId)
    {
        var menu = await _context.ServiceMenus
            .Where(m => m.ServiceId == serviceId && m.IsActive)
            .Include(m => m.Categories.Where(c => c.IsVisible && !c.IsDeleted).OrderBy(c => c.SortOrder))
                .ThenInclude(c => c.Items.Where(i => !i.IsDeleted).OrderBy(i => i.SortOrder))
                    .ThenInclude(i => i.Offer)
            .FirstOrDefaultAsync();

        if (menu == null)
        {
            return Ok(new
            {
                Id = 0,
                ServiceId = serviceId,
                Description = (string?)null,
                IsActive = false,
                Categories = Array.Empty<object>()
            });
        }

        var result = MapMenuToDto(menu);
        return Ok(result);
    }

    // ─────────────────────────────────────────────────────────────────────
    // POST — Provider: create menu (or return existing)
    // ─────────────────────────────────────────────────────────────────────
    [HttpPost]
    [Authorize]
    public async Task<IActionResult> CreateMenu(int serviceId, [FromBody] CreateMenuRequest req)
    {
        if (!await IsOwnerOrAdmin(serviceId)) return Forbid();

        var existing = await _context.ServiceMenus.FirstOrDefaultAsync(m => m.ServiceId == serviceId);
        if (existing != null) return Conflict(new { message = "القائمة موجودة بالفعل." });

        var menu = new ServiceMenu(serviceId, req.Description);
        _context.ServiceMenus.Add(menu);
        await _context.SaveChangesAsync();

        return CreatedAtAction(nameof(GetMenu), new { serviceId }, new { id = menu.Id });
    }

    [HttpPut]
    [Authorize]
    public async Task<IActionResult> UpdateMenu(int serviceId, [FromBody] UpdateMenuRequest req)
    {
        if (!await IsOwnerOrAdmin(serviceId)) return Forbid();

        var menu = await _context.ServiceMenus.FirstOrDefaultAsync(m => m.ServiceId == serviceId);
        if (menu == null) return NotFound();

        menu.Update(req.Description, req.IsActive);
        await _context.SaveChangesAsync();
        return NoContent();
    }

    // ─────────────────────────────────────────────────────────────────────
    // Categories
    // ─────────────────────────────────────────────────────────────────────
    [HttpPost("categories")]
    [Authorize]
    public async Task<IActionResult> AddCategory(int serviceId, [FromBody] SaveCategoryRequest req)
    {
        if (!await IsOwnerOrAdmin(serviceId)) return Forbid();

        var menu = await GetOrCreateMenu(serviceId);
        var cat = new MenuCategory(menu.Id, req.Name, req.Description, req.Icon, req.SortOrder);
        _context.MenuCategories.Add(cat);
        await _context.SaveChangesAsync();
        return Ok(new { id = cat.Id, name = cat.Name });
    }

    [HttpPut("categories/{categoryId}")]
    [Authorize]
    public async Task<IActionResult> UpdateCategory(int serviceId, int categoryId, [FromBody] SaveCategoryRequest req)
    {
        if (!await IsOwnerOrAdmin(serviceId)) return Forbid();

        var cat = await GetCategoryForService(serviceId, categoryId);
        if (cat == null) return NotFound();

        cat.Update(req.Name, req.Description, req.Icon, req.SortOrder, req.IsVisible);
        await _context.SaveChangesAsync();
        return NoContent();
    }

    [HttpDelete("categories/{categoryId}")]
    [Authorize]
    public async Task<IActionResult> DeleteCategory(int serviceId, int categoryId)
    {
        if (!await IsOwnerOrAdmin(serviceId)) return Forbid();

        var cat = await GetCategoryForService(serviceId, categoryId);
        if (cat == null) return NotFound();

        cat.IsDeleted = true;
        cat.DeletedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();
        return NoContent();
    }

    // ─────────────────────────────────────────────────────────────────────
    // Items
    // ─────────────────────────────────────────────────────────────────────
    [HttpPost("categories/{categoryId}/items")]
    [Authorize]
    public async Task<IActionResult> AddItem(int serviceId, int categoryId, [FromBody] SaveItemRequest req)
    {
        if (!await IsOwnerOrAdmin(serviceId)) return Forbid();

        var cat = await GetCategoryForService(serviceId, categoryId);
        if (cat == null) return NotFound();

        var item = new MenuItem(categoryId, req.Name, req.Description, req.Price, req.SortOrder);
        item.Update(req.Name, req.Description, req.Price, req.DiscountedPrice, req.DiscountLabel,
            req.IsRecommended, req.IsNew, req.IsBestSeller, req.IsAvailable, req.SortOrder);
        _context.MenuItems.Add(item);
        await _context.SaveChangesAsync();
        return Ok(new { id = item.Id });
    }

    [HttpPut("categories/{categoryId}/items/{itemId}")]
    [Authorize]
    public async Task<IActionResult> UpdateItem(int serviceId, int categoryId, int itemId, [FromBody] SaveItemRequest req)
    {
        if (!await IsOwnerOrAdmin(serviceId)) return Forbid();

        var item = await GetItemForService(serviceId, itemId);
        if (item == null) return NotFound();

        item.Update(req.Name, req.Description, req.Price, req.DiscountedPrice, req.DiscountLabel,
            req.IsRecommended, req.IsNew, req.IsBestSeller, req.IsAvailable, req.SortOrder);
        await _context.SaveChangesAsync();
        return NoContent();
    }

    [HttpDelete("categories/{categoryId}/items/{itemId}")]
    [Authorize]
    public async Task<IActionResult> DeleteItem(int serviceId, int categoryId, int itemId)
    {
        if (!await IsOwnerOrAdmin(serviceId)) return Forbid();

        var item = await GetItemForService(serviceId, itemId);
        if (item == null) return NotFound();

        item.IsDeleted = true;
        item.DeletedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();
        return NoContent();
    }

    [HttpPatch("categories/{categoryId}/items/{itemId}/availability")]
    [Authorize]
    public async Task<IActionResult> SetItemAvailability(int serviceId, int categoryId, int itemId, [FromBody] AvailabilityRequest req)
    {
        if (!await IsOwnerOrAdmin(serviceId)) return Forbid();

        var item = await GetItemForService(serviceId, itemId);
        if (item == null) return NotFound();

        item.SetAvailability(req.IsAvailable);
        await _context.SaveChangesAsync();
        return NoContent();
    }

    // ─────────────────────────────────────────────────────────────────────
    // Offers
    // ─────────────────────────────────────────────────────────────────────
    [HttpPost("categories/{categoryId}/items/{itemId}/offer")]
    [Authorize]
    public async Task<IActionResult> SetOffer(int serviceId, int categoryId, int itemId, [FromBody] SaveOfferRequest req)
    {
        if (!await IsOwnerOrAdmin(serviceId)) return Forbid();

        var item = await _context.MenuItems
            .Include(i => i.Offer)
            .FirstOrDefaultAsync(i => i.Id == itemId);
        if (item == null) return NotFound();

        if (item.Offer != null)
        {
            item.Offer.Update(req.OfferTitle, req.StartsAt, req.ExpiresAt, req.MaxQuantity, req.IsActive);
        }
        else
        {
            var offer = new MenuItemOffer(itemId, req.OfferTitle, req.StartsAt, req.ExpiresAt, req.MaxQuantity);
            _context.MenuItemOffers.Add(offer);
        }

        await _context.SaveChangesAsync();
        return NoContent();
    }

    [HttpDelete("categories/{categoryId}/items/{itemId}/offer")]
    [Authorize]
    public async Task<IActionResult> DeleteOffer(int serviceId, int categoryId, int itemId)
    {
        if (!await IsOwnerOrAdmin(serviceId)) return Forbid();

        var offer = await _context.MenuItemOffers.FirstOrDefaultAsync(o => o.MenuItemId == itemId);
        if (offer == null) return NotFound();

        offer.IsDeleted = true;
        offer.DeletedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();
        return NoContent();
    }

    // ─────────────────────────────────────────────────────────────────────
    // Image Upload for item
    // ─────────────────────────────────────────────────────────────────────
    [HttpPost("categories/{categoryId}/items/{itemId}/image")]
    [Authorize]
    public async Task<IActionResult> UploadItemImage(int serviceId, int categoryId, int itemId, IFormFile file)
    {
        if (!await IsOwnerOrAdmin(serviceId)) return Forbid();

        var item = await GetItemForService(serviceId, itemId);
        if (item == null) return NotFound();

        if (file == null || file.Length == 0) return BadRequest("لم يتم رفع صورة.");

        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        var allowedExts = new[] { ".jpg", ".jpeg", ".png", ".webp", ".gif", ".jfif", ".bmp", ".heic", ".heif", ".avif" };
        if (!allowedExts.Contains(ext))
            return BadRequest("نوع الملف غير مدعوم. الصيغ المدعومة: JPG, PNG, WEBP, GIF, JFIF, BMP");

        try
        {
            var folderPath = _imageStorage.GetFolderPath("menu");
            var fileName = $"{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}_{Guid.NewGuid():N}.webp";
            var fullPath = Path.Combine(folderPath, fileName);

            using var inputStream = file.OpenReadStream();
            using var img = await Image.LoadAsync<Rgba32>(inputStream);

            // 1. تدوير الصورة تلقائياً وإزالة كافة بيانات EXIF / IPTC / XMP غير المرئية لتقليص الحجم للحد الأدنى
            img.Mutate(x => x.AutoOrient());
            img.Metadata.ExifProfile = null;
            img.Metadata.IptcProfile = null;
            img.Metadata.XmpProfile = null;

            // 2. ضبط الأبعاد القصوى (600x600 مثالية وممتازة لكافة شاشات الموبايل والريتينا)
            const int maxWidth = 600;
            const int maxHeight = 600;
            if (img.Width > maxWidth || img.Height > maxHeight)
            {
                img.Mutate(x => x.Resize(new ResizeOptions
                {
                    Size = new Size(maxWidth, maxHeight),
                    Mode = ResizeMode.Max,
                    Sampler = KnownResamplers.Lanczos3
                }));
            }

            // 3. ضغط بصيغة WebP بأعلى خوارزمية جودة ضغط (BestQuality) وجودة ممتازة وحجم صغير جداً
            var webpEncoder = new WebpEncoder
            {
                FileFormat = WebpFileFormatType.Lossy,
                Quality = 68,
                TransparentColorMode = WebpTransparentColorMode.Preserve,
                Method = WebpEncodingMethod.BestQuality
            };

            await using (var fileStream = new FileStream(fullPath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, useAsync: true))
            {
                await img.SaveAsync(fileStream, webpEncoder);
            }

            // 4. فحص تكيفي للحجم: إذا تجاوزت الصورة 45KB بسبب تفاصيل دقيقة، نقوم بضغط إضافي ذكي للحفاظ على أصغر حجم ممكن
            var fileInfo = new FileInfo(fullPath);
            if (fileInfo.Exists && fileInfo.Length > 45 * 1024)
            {
                var aggressiveEncoder = new WebpEncoder
                {
                    FileFormat = WebpFileFormatType.Lossy,
                    Quality = 52,
                    TransparentColorMode = WebpTransparentColorMode.Preserve,
                    Method = WebpEncodingMethod.BestQuality
                };

                await using (var outStream = new FileStream(fullPath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, useAsync: true))
                {
                    await img.SaveAsync(outStream, aggressiveEncoder);
                }
            }

            // 5. حذف الصورة القديمة للمنتج من القرص إن وجدت لتوفير المساحة وتجنب تراكم الملفات
            if (!string.IsNullOrEmpty(item.ImageUrl) && item.ImageUrl.StartsWith("/images/menu/"))
            {
                try
                {
                    var oldFileName = Path.GetFileName(item.ImageUrl);
                    var oldPath = Path.Combine(folderPath, oldFileName);
                    if (System.IO.File.Exists(oldPath))
                    {
                        System.IO.File.Delete(oldPath);
                    }
                }
                catch { }
            }

            var url = $"/images/menu/{fileName}";
            item.SetImage(url);
            await _context.SaveChangesAsync();
            return Ok(new { imageUrl = url });
        }
        catch (Exception ex)
        {
            return StatusCode(500, new { message = "حدث خطأ أثناء معالجة وحفظ الصورة: " + ex.Message });
        }
    }

    [HttpDelete("categories/{categoryId}/items/{itemId}/image")]
    [Authorize]
    public async Task<IActionResult> RemoveItemImage(int serviceId, int categoryId, int itemId)
    {
        if (!await IsOwnerOrAdmin(serviceId)) return Forbid();

        var item = await GetItemForService(serviceId, itemId);
        if (item == null) return NotFound();

        if (!string.IsNullOrEmpty(item.ImageUrl) && item.ImageUrl.StartsWith("/images/menu/"))
        {
            try
            {
                var folderPath = _imageStorage.GetFolderPath("menu");
                var oldFileName = Path.GetFileName(item.ImageUrl);
                var oldPath = Path.Combine(folderPath, oldFileName);
                if (System.IO.File.Exists(oldPath))
                {
                    System.IO.File.Delete(oldPath);
                }
            }
            catch { }
        }

        item.SetImage(null);
        await _context.SaveChangesAsync();
        return Ok(new { success = true });
    }

    // ─────────────────────────────────────────────────────────────────────
    // Helpers
    // ─────────────────────────────────────────────────────────────────────
    private async Task<bool> IsOwnerOrAdmin(int serviceId)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)
                     ?? User.FindFirst("sub")?.Value
                     ?? User.FindFirst("nameid")?.Value;
        var isAdmin = User.IsInRole("Admin") || User.IsInRole("SuperAdmin");
        if (isAdmin) return true;

        var service = await _context.Services
            .Include(s => s.ProviderProfile)
            .FirstOrDefaultAsync(s => s.Id == serviceId);

        if (service == null) return false;
        return (service.ProviderProfile != null && service.ProviderProfile.UserId == userId)
            || (!string.IsNullOrEmpty(service.UserCreated) && service.UserCreated == userId);
    }

    private async Task<ServiceMenu> GetOrCreateMenu(int serviceId)
    {
        var menu = await _context.ServiceMenus.FirstOrDefaultAsync(m => m.ServiceId == serviceId);
        if (menu != null) return menu;

        menu = new ServiceMenu(serviceId);
        _context.ServiceMenus.Add(menu);
        await _context.SaveChangesAsync();
        return menu;
    }

    private async Task<MenuCategory?> GetCategoryForService(int serviceId, int categoryId)
    {
        return await _context.MenuCategories
            .Include(c => c.ServiceMenu)
            .FirstOrDefaultAsync(c => c.Id == categoryId && c.ServiceMenu!.ServiceId == serviceId);
    }

    private async Task<MenuItem?> GetItemForService(int serviceId, int itemId)
    {
        return await _context.MenuItems
            .Include(i => i.MenuCategory)
                .ThenInclude(c => c.ServiceMenu)
            .FirstOrDefaultAsync(i => i.Id == itemId
                && i.MenuCategory != null
                && i.MenuCategory.ServiceMenu != null
                && i.MenuCategory.ServiceMenu.ServiceId == serviceId);
    }

    private static object MapMenuToDto(ServiceMenu menu) => new
    {
        menu.Id,
        menu.ServiceId,
        menu.Description,
        menu.IsActive,
        Categories = menu.Categories.Select(c => new
        {
            c.Id,
            c.Name,
            c.Description,
            c.Icon,
            c.SortOrder,
            c.IsVisible,
            Items = c.Items.Select(i => new
            {
                i.Id,
                i.Name,
                i.Description,
                i.Price,
                i.DiscountedPrice,
                i.DiscountLabel,
                i.EffectivePrice,
                i.HasDiscount,
                i.IsRecommended,
                i.IsNew,
                i.IsBestSeller,
                i.IsAvailable,
                i.ImageUrl,
                i.SortOrder,
                Offer = i.Offer == null ? null : new
                {
                    i.Offer.OfferTitle,
                    i.Offer.StartsAt,
                    i.Offer.ExpiresAt,
                    i.Offer.MaxQuantity,
                    i.Offer.QuantitySold,
                    i.Offer.RemainingQuantity,
                    i.Offer.IsCurrentlyActive
                }
            })
        })
    };
}

// ── DTOs ──────────────────────────────────────────────────────────────────────
public record CreateMenuRequest(string? Description);
public record UpdateMenuRequest(string? Description, bool IsActive);

public record SaveCategoryRequest(
    string Name,
    string? Description,
    string? Icon,
    int SortOrder,
    bool IsVisible = true);

public record SaveItemRequest(
    string Name,
    string? Description,
    decimal? Price,
    decimal? DiscountedPrice,
    string? DiscountLabel,
    bool IsRecommended,
    bool IsNew,
    bool IsBestSeller,
    bool IsAvailable,
    int SortOrder);

public record SaveOfferRequest(
    string OfferTitle,
    DateTime? StartsAt,
    DateTime? ExpiresAt,
    int? MaxQuantity,
    bool IsActive = true);

public record AvailabilityRequest(bool IsAvailable);
