using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace Khadamat.Domain.Entities;

public enum OrderStatus
{
    Pending = 0,        // قيد الانتظار
    Confirmed = 1,      // تم التأكيد
    Preparing = 2,      // جاري التجهيز
    OutForDelivery = 3, // خرج للتوصيل
    Completed = 4,      // تم التسليم
    Cancelled = 5       // ملغي
}

public class Order : BaseEntity
{
    public int ServiceId { get; set; }
    public Service? Service { get; set; }

    public string? CustomerUserId { get; set; }

    [Required]
    [MaxLength(150)]
    public string CustomerName { get; set; } = string.Empty;

    [Required]
    [MaxLength(50)]
    public string CustomerPhone { get; set; } = string.Empty;

    [MaxLength(500)]
    public string? DeliveryAddress { get; set; }

    [MaxLength(1000)]
    public string? Notes { get; set; }

    [MaxLength(500)]
    public string? AttachmentUrl { get; set; }

    public decimal TotalAmount { get; set; }

    public OrderStatus Status { get; set; } = OrderStatus.Pending;

    public ICollection<OrderItem> Items { get; set; } = new List<OrderItem>();

    public Order()
    {
        CreatedAt = DateTime.UtcNow;
    }
}
