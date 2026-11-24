namespace Khadamat.Domain.Entities;

/// <summary>
/// عرض محدود المدة أو الكمية مرتبط بعنصر في القائمة
/// </summary>
public class MenuItemOffer : BaseEntity
{
    public int MenuItemId { get; private set; }
    public string OfferTitle { get; private set; } = string.Empty;  // "عرض رمضان"، "أوفر لايتد"
    public DateTime? StartsAt { get; private set; }
    public DateTime? ExpiresAt { get; private set; }
    public int? MaxQuantity { get; private set; }     // null = غير محدود الكمية
    public int QuantitySold { get; private set; }     // كم بيع حتى الآن
    public bool IsActive { get; private set; } = true;

    // Navigation
    public virtual MenuItem? MenuItem { get; private set; }

    protected MenuItemOffer() { }

    public MenuItemOffer(int menuItemId, string offerTitle,
        DateTime? startsAt = null, DateTime? expiresAt = null,
        int? maxQuantity = null)
    {
        MenuItemId = menuItemId;
        OfferTitle = offerTitle;
        StartsAt = startsAt;
        ExpiresAt = expiresAt;
        MaxQuantity = maxQuantity;
        QuantitySold = 0;
        IsActive = true;
    }

    public void Update(string offerTitle, DateTime? startsAt, DateTime? expiresAt,
        int? maxQuantity, bool isActive)
    {
        OfferTitle = offerTitle;
        StartsAt = startsAt;
        ExpiresAt = expiresAt;
        MaxQuantity = maxQuantity;
        IsActive = isActive;
        UpdatedAt = DateTime.UtcNow;
    }

    public void IncrementSold()
    {
        QuantitySold++;
        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>هل العرض ساري حالياً؟</summary>
    public bool IsCurrentlyActive
    {
        get
        {
            if (!IsActive) return false;
            var now = DateTime.UtcNow;
            if (StartsAt.HasValue && now < StartsAt.Value) return false;
            if (ExpiresAt.HasValue && now > ExpiresAt.Value) return false;
            if (MaxQuantity.HasValue && QuantitySold >= MaxQuantity.Value) return false;
            return true;
        }
    }

    /// <summary>الكمية المتبقية (null = غير محدود)</summary>
    public int? RemainingQuantity => MaxQuantity.HasValue ? MaxQuantity.Value - QuantitySold : null;
}
