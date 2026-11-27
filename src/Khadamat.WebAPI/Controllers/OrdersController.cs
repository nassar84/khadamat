using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using Khadamat.Infrastructure.Persistence;
using Khadamat.Domain.Entities;
using Khadamat.Application.Interfaces;

namespace Khadamat.WebAPI.Controllers;

[ApiController]
[Route("v1/orders")]
public class OrdersController : ControllerBase
{
    private readonly KhadamatDbContext _context;
    private readonly INotificationService _notificationService;

    public OrdersController(KhadamatDbContext context, INotificationService notificationService)
    {
        _context = context;
        _notificationService = notificationService;
    }

    // ─────────────────────────────────────────────────────────────────────
    // POST /v1/orders — Submit new order
    // ─────────────────────────────────────────────────────────────────────
    [HttpPost]
    public async Task<IActionResult> CreateOrder([FromBody] CreateOrderDto req)
    {
        var hasItems = req?.Items != null && req.Items.Any();
        var hasAttachment = !string.IsNullOrWhiteSpace(req?.AttachmentUrl);

        if (req == null || req.ServiceId <= 0 || (!hasItems && !hasAttachment))
        {
            return BadRequest(new { message = "بيانات الطلب غير مكتملة. يرجى اختيار أصناف أو إرفاق روشتة/صورة للطلب." });
        }

        var service = await _context.Services
            .Include(s => s.ProviderProfile)
            .FirstOrDefaultAsync(s => s.Id == req.ServiceId);

        if (service == null)
        {
            return NotFound(new { message = "الخدمة غير موجودة." });
        }

        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)
                     ?? User.FindFirst("sub")?.Value
                     ?? User.FindFirst("nameid")?.Value;

        var order = new Order
        {
            ServiceId = req.ServiceId,
            CustomerUserId = userId,
            CustomerName = string.IsNullOrWhiteSpace(req.CustomerName) ? "عميل خدماوي" : req.CustomerName.Trim(),
            CustomerPhone = string.IsNullOrWhiteSpace(req.CustomerPhone) ? "" : req.CustomerPhone.Trim(),
            DeliveryAddress = req.DeliveryAddress?.Trim(),
            Notes = req.Notes?.Trim(),
            AttachmentUrl = req.AttachmentUrl?.Trim(),
            Status = OrderStatus.Pending,
            CreatedAt = DateTime.UtcNow
        };

        decimal total = 0;
        if (req.Items != null)
        {
            foreach (var item in req.Items)
            {
                var unitPrice = item.UnitPrice ?? 0;
                var subTotal = unitPrice * item.Quantity;
                total += subTotal;

                order.Items.Add(new OrderItem
                {
                    MenuItemId = item.MenuItemId,
                    ItemName = item.ItemName,
                    UnitPrice = unitPrice,
                    Quantity = item.Quantity > 0 ? item.Quantity : 1,
                    SubTotal = subTotal,
                    Notes = item.Notes?.Trim()
                });
            }
        }

        order.TotalAmount = total;
        _context.Orders.Add(order);
        await _context.SaveChangesAsync();

        // Send Notification to Provider
        try
        {
            var providerUserId = service.ProviderProfile?.UserId ?? service.UserCreated;
            if (!string.IsNullOrEmpty(providerUserId))
            {
                var notificationTitle = "طلب جديد 📦";
                var notificationMessage = $"لديك طلب جديد رقم #{order.Id} بقيمة {order.TotalAmount:N0} ج.م من {order.CustomerName}";
                var targetLink = $"/provider/services/{order.ServiceId}/orders";

                await _notificationService.SendNotificationAsync(
                    providerUserId,
                    notificationTitle,
                    notificationMessage,
                    type: "Order",
                    link: targetLink
                );
            }
        }
        catch (Exception ex)
        {
            // Do not fail order creation if notification fails
            Console.WriteLine($"Failed to notify provider: {ex.Message}");
        }

        return Ok(new
        {
            orderId = order.Id,
            serviceId = order.ServiceId,
            totalAmount = order.TotalAmount,
            status = order.Status.ToString(),
            createdAt = order.CreatedAt
        });
    }

    // ─────────────────────────────────────────────────────────────────────
    // GET /v1/orders/my-orders — Get customer's orders history
    // ─────────────────────────────────────────────────────────────────────
    [HttpGet("my-orders")]
    [Authorize]
    public async Task<IActionResult> GetMyOrders()
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)
                     ?? User.FindFirst("sub")?.Value
                     ?? User.FindFirst("nameid")?.Value;

        if (string.IsNullOrEmpty(userId)) return Unauthorized();

        var orders = await _context.Orders
            .Where(o => o.CustomerUserId == userId && !o.IsDeleted)
            .Include(o => o.Service)
            .Include(o => o.Items)
            .OrderByDescending(o => o.CreatedAt)
            .ToListAsync();

        var result = orders.Select(o => MapOrderDto(o));
        return Ok(result);
    }

    // ─────────────────────────────────────────────────────────────────────
    // GET /v1/orders/service/{serviceId} — Get service orders (Provider/Admin)
    // ─────────────────────────────────────────────────────────────────────
    [HttpGet("service/{serviceId}")]
    [Authorize]
    public async Task<IActionResult> GetServiceOrders(int serviceId)
    {
        if (!await IsOwnerOrAdmin(serviceId)) return Forbid();

        var orders = await _context.Orders
            .Where(o => o.ServiceId == serviceId && !o.IsDeleted)
            .Include(o => o.Service)
            .Include(o => o.Items)
            .OrderByDescending(o => o.CreatedAt)
            .ToListAsync();

        var result = orders.Select(o => MapOrderDto(o));
        return Ok(result);
    }

    // ─────────────────────────────────────────────────────────────────────
    // PUT /v1/orders/{orderId}/status — Update order status (Provider/Admin)
    // ─────────────────────────────────────────────────────────────────────
    [HttpPut("{orderId}/status")]
    [Authorize]
    public async Task<IActionResult> UpdateOrderStatus(int orderId, [FromBody] UpdateOrderStatusDto req)
    {
        var order = await _context.Orders
            .Include(o => o.Service)
                .ThenInclude(s => s!.ProviderProfile)
            .FirstOrDefaultAsync(o => o.Id == orderId && !o.IsDeleted);

        if (order == null) return NotFound(new { message = "الطلب غير موجود." });

        if (!await IsOwnerOrAdmin(order.ServiceId)) return Forbid();

        order.Status = req.Status;
        order.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        // Send status update notification to customer if they are a registered user
        if (!string.IsNullOrEmpty(order.CustomerUserId))
        {
            try
            {
                var statusText = req.Status switch
                {
                    OrderStatus.Confirmed => "تم تأكيد طلبك بنجاح ✅",
                    OrderStatus.Preparing => "جاري تجهيز طلبك في المطعم/المحل 👨‍🍳",
                    OrderStatus.OutForDelivery => "طلبك في الطريق إليك الآن 🛵",
                    OrderStatus.Completed => "تم تسليم طلبك، بالهناء والشفاء! 🎉",
                    OrderStatus.Cancelled => "تم إلغاء الطلب ❌",
                    _ => "تم تحديث حالة طلبك"
                };

                await _notificationService.SendNotificationAsync(
                    order.CustomerUserId,
                    "تحديث على طلبك 📦",
                    $"طلبك رقم #{order.Id} من {order.Service?.Name}: {statusText}",
                    type: "Order",
                    link: "/my-orders"
                );
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Failed to notify customer: {ex.Message}");
            }
        }

        return Ok(new { orderId = order.Id, status = order.Status.ToString() });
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

    private static object MapOrderDto(Order o) => new
    {
        o.Id,
        o.ServiceId,
        ServiceName = o.Service?.Name ?? "خدمة",
        o.CustomerUserId,
        o.CustomerName,
        o.CustomerPhone,
        o.DeliveryAddress,
        o.Notes,
        o.AttachmentUrl,
        o.TotalAmount,
        Status = (int)o.Status,
        StatusName = o.Status.ToString(),
        StatusArabic = o.Status switch
        {
            OrderStatus.Pending => "قيد الانتظار",
            OrderStatus.Confirmed => "تم التأكيد",
            OrderStatus.Preparing => "جاري التجهيز",
            OrderStatus.OutForDelivery => "خرج للتوصيل",
            OrderStatus.Completed => "تم التسليم",
            OrderStatus.Cancelled => "ملغي",
            _ => "غير محدد"
        },
        o.CreatedAt,
        Items = o.Items.Select(i => new
        {
            i.Id,
            i.MenuItemId,
            i.ItemName,
            i.UnitPrice,
            i.Quantity,
            i.SubTotal,
            i.Notes
        })
    };
}

// ── DTOs ──────────────────────────────────────────────────────────────────────
public class CreateOrderDto
{
    public int ServiceId { get; set; }
    public string? CustomerName { get; set; }
    public string? CustomerPhone { get; set; }
    public string? DeliveryAddress { get; set; }
    public string? Notes { get; set; }
    public string? AttachmentUrl { get; set; }
    public List<CreateOrderItemDto> Items { get; set; } = new();
}

public class CreateOrderItemDto
{
    public int MenuItemId { get; set; }
    public string ItemName { get; set; } = string.Empty;
    public decimal? UnitPrice { get; set; }
    public int Quantity { get; set; } = 1;
    public string? Notes { get; set; }
}

public class UpdateOrderStatusDto
{
    public OrderStatus Status { get; set; }
}
