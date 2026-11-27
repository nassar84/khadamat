using System;
using System.Collections.Generic;
using System.Linq;
using Khadamat.BlazorUI.Models;

namespace Khadamat.BlazorUI.State;

public class CartItemModel
{
    public int ItemId { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal? Price { get; set; }
    public decimal? DiscountedPrice { get; set; }
    public decimal? EffectivePrice => DiscountedPrice ?? Price;
    public string? ImageUrl { get; set; }
    public int Quantity { get; set; } = 1;
    public string? Notes { get; set; }
    public string? DiscountLabel { get; set; }

    public decimal SubTotal => (EffectivePrice ?? 0) * Quantity;
}

public class CartState
{
    public int? CurrentServiceId { get; private set; }
    public string? CurrentServiceName { get; private set; }
    public string? ProviderWhatsApp { get; private set; }
    public string? ProviderPhone { get; private set; }
    public string? AttachmentUrl { get; private set; }

    public void SetAttachment(string? url)
    {
        AttachmentUrl = url;
        NotifyStateChanged();
    }

    private readonly List<CartItemModel> _items = new();
    public IReadOnlyList<CartItemModel> Items => _items.AsReadOnly();

    public event Action? OnChange;

    public int TotalCount => _items.Sum(i => i.Quantity);
    public decimal TotalPrice => _items.Sum(i => i.SubTotal);
    public bool HasItems => _items.Any();

    public void AddItem(MenuItemViewModel item, int serviceId, string serviceName, string? whatsApp = null, string? phone = null)
    {
        // If switching to another service, clear existing items
        if (CurrentServiceId.HasValue && CurrentServiceId.Value != serviceId)
        {
            _items.Clear();
        }

        CurrentServiceId = serviceId;
        CurrentServiceName = serviceName;
        ProviderWhatsApp = whatsApp;
        ProviderPhone = phone;

        var existing = _items.FirstOrDefault(i => i.ItemId == item.Id);
        if (existing != null)
        {
            existing.Quantity++;
        }
        else
        {
            _items.Add(new CartItemModel
            {
                ItemId = item.Id,
                Name = item.Name,
                Price = item.Price,
                DiscountedPrice = item.DiscountedPrice,
                ImageUrl = item.ImageUrl,
                Quantity = 1,
                DiscountLabel = item.DiscountLabel
            });
        }

        NotifyStateChanged();
    }

    public void UpdateQuantity(int itemId, int delta)
    {
        var item = _items.FirstOrDefault(i => i.ItemId == itemId);
        if (item == null) return;

        item.Quantity += delta;
        if (item.Quantity <= 0)
        {
            _items.Remove(item);
        }

        if (!_items.Any())
        {
            CurrentServiceId = null;
            CurrentServiceName = null;
        }

        NotifyStateChanged();
    }

    public void RemoveItem(int itemId)
    {
        _items.RemoveAll(i => i.ItemId == itemId);
        if (!_items.Any())
        {
            CurrentServiceId = null;
            CurrentServiceName = null;
        }
        NotifyStateChanged();
    }

    public void SetNotes(int itemId, string? notes)
    {
        var item = _items.FirstOrDefault(i => i.ItemId == itemId);
        if (item != null)
        {
            item.Notes = notes;
            NotifyStateChanged();
        }
    }

    public void Clear()
    {
        _items.Clear();
        CurrentServiceId = null;
        CurrentServiceName = null;
        ProviderWhatsApp = null;
        ProviderPhone = null;
        AttachmentUrl = null;
        NotifyStateChanged();
    }

    /// <summary>
    /// صياغة رسالة الطلب بصيغة احترافية جاهزة للواتساب
    /// </summary>
    public string GenerateWhatsAppMessage(string? customerName, string? customerPhone, string? address, string? generalNotes, int? orderId = null, string? attachmentUrl = null)
    {
        var sb = new System.Text.StringBuilder();
        var orderNumStr = orderId.HasValue ? $" [طلب رقم #{orderId.Value}]" : "";
        sb.AppendLine($"👋 السلام عليكم، أود تقديم طلب{orderNumStr} من: *{CurrentServiceName}* عبر منصة خدماوي:");
        sb.AppendLine();
        if (orderId.HasValue)
        {
            sb.AppendLine($"🔢 *رقم الطلب:* #{orderId.Value}");
        }
        sb.AppendLine("📋 *تفاصيل الطلب:*");

        int index = 1;
        foreach (var item in _items)
        {
            var priceStr = item.EffectivePrice.HasValue ? $"{item.EffectivePrice.Value * item.Quantity:N0} ج" : "بالاتفاق";
            sb.AppendLine($"{index}. {item.Name} × {item.Quantity} ({priceStr})");
            if (!string.IsNullOrWhiteSpace(item.Notes))
            {
                sb.AppendLine($"   ملاحظة: _{item.Notes}_");
            }
            index++;
        }

        var effectiveAttachment = !string.IsNullOrWhiteSpace(attachmentUrl) ? attachmentUrl : AttachmentUrl;
        if (!string.IsNullOrWhiteSpace(effectiveAttachment))
        {
            sb.AppendLine();
            sb.AppendLine($"📸 *صورة مرفقة (روشتة/تفاصيل):* {effectiveAttachment}");
        }

        sb.AppendLine();
        sb.AppendLine($"💰 *إجمالي الحساب التقديري:* {TotalPrice:N0} ج.م");

        if (!string.IsNullOrWhiteSpace(customerName) || !string.IsNullOrWhiteSpace(address) || !string.IsNullOrWhiteSpace(customerPhone))
        {
            sb.AppendLine();
            sb.AppendLine("👤 *بيانات العميل والتوصيل:*");
            if (!string.IsNullOrWhiteSpace(customerName)) sb.AppendLine($"• الاسم: {customerName}");
            if (!string.IsNullOrWhiteSpace(customerPhone)) sb.AppendLine($"• الهاتف: {customerPhone}");
            if (!string.IsNullOrWhiteSpace(address)) sb.AppendLine($"• العنوان: {address}");
        }

        if (!string.IsNullOrWhiteSpace(generalNotes))
        {
            sb.AppendLine();
            sb.AppendLine($"📝 *ملاحظات إضافية:* {generalNotes}");
        }

        sb.AppendLine();
        sb.AppendLine("طلب مُرسل عبر منصة خدماوي 🌟");

        return sb.ToString();
    }

    private void NotifyStateChanged() => OnChange?.Invoke();
}
