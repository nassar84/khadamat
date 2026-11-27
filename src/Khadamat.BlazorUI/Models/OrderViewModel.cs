using System;
using System.Collections.Generic;

namespace Khadamat.BlazorUI.Models;

public class OrderViewModel
{
    public int Id { get; set; }
    public int ServiceId { get; set; }
    public string ServiceName { get; set; } = string.Empty;
    public string? CustomerUserId { get; set; }
    public string CustomerName { get; set; } = string.Empty;
    public string CustomerPhone { get; set; } = string.Empty;
    public string? DeliveryAddress { get; set; }
    public string? Notes { get; set; }
    public string? AttachmentUrl { get; set; }
    public decimal TotalAmount { get; set; }
    public int Status { get; set; }
    public string StatusName { get; set; } = string.Empty;
    public string StatusArabic { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public List<OrderItemViewModel> Items { get; set; } = new();

    public string StatusBadgeClass => Status switch
    {
        0 => "bg-warning text-dark",    // Pending
        1 => "bg-info text-dark",       // Confirmed
        2 => "bg-primary text-white",   // Preparing
        3 => "bg-indigo text-white",    // OutForDelivery
        4 => "bg-success text-white",   // Completed
        5 => "bg-danger text-white",    // Cancelled
        _ => "bg-secondary text-white"
    };

    public string StatusIcon => Status switch
    {
        0 => "fa-solid fa-clock",
        1 => "fa-solid fa-circle-check",
        2 => "fa-solid fa-fire-burner",
        3 => "fa-solid fa-motorcycle",
        4 => "fa-solid fa-circle-check",
        5 => "fa-solid fa-circle-xmark",
        _ => "fa-solid fa-receipt"
    };
}

public class OrderItemViewModel
{
    public int Id { get; set; }
    public int MenuItemId { get; set; }
    public string ItemName { get; set; } = string.Empty;
    public decimal UnitPrice { get; set; }
    public int Quantity { get; set; }
    public decimal SubTotal { get; set; }
    public string? Notes { get; set; }
}

public class CreateOrderRequest
{
    public int ServiceId { get; set; }
    public string? CustomerName { get; set; }
    public string? CustomerPhone { get; set; }
    public string? DeliveryAddress { get; set; }
    public string? Notes { get; set; }
    public string? AttachmentUrl { get; set; }
    public List<CreateOrderItemRequest> Items { get; set; } = new();
}

public class CreateOrderItemRequest
{
    public int MenuItemId { get; set; }
    public string ItemName { get; set; } = string.Empty;
    public decimal? UnitPrice { get; set; }
    public int Quantity { get; set; }
    public string? Notes { get; set; }
}

public class CreateOrderResponse
{
    public int OrderId { get; set; }
    public int ServiceId { get; set; }
    public decimal TotalAmount { get; set; }
    public string Status { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
}
