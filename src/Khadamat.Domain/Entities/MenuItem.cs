namespace Khadamat.Domain.Entities;

/// <summary>
/// عنصر/منتج داخل قسم من القائمة (مثل: كباب حلبي، دجاج مشوي، كنافة)
/// </summary>
public class MenuItem : BaseEntity
{
    public int MenuCategoryId { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public string? Description { get; private set; }

    // السعر والخصم
    public decimal? Price { get; private set; }             // السعر الأصلي (null = بالاتفاق)
    public decimal? DiscountedPrice { get; private set; }   // السعر بعد الخصم
    public string? DiscountLabel { get; private set; }      // "خصم 20%" أو "عرض خاص"
    public string? SizesJson { get; private set; }          // مقاسات الصنف وأسعارها بصيغة JSON

    // الوسوم
    public bool IsRecommended { get; private set; }         // ⭐ موصى به
    public bool IsNew { get; private set; }                 // 🆕 جديد
    public bool IsBestSeller { get; private set; }          // 🔥 الأكثر طلباً

    // الصورة والحالة
    public string? ImageUrl { get; private set; }
    public bool IsAvailable { get; private set; } = true;  // متاح حالياً
    public int SortOrder { get; private set; }

    // Navigation
    public virtual MenuCategory? MenuCategory { get; private set; }
    public virtual MenuItemOffer? Offer { get; private set; }

    protected MenuItem() { }

    public MenuItem(int menuCategoryId, string name, string? description = null,
        decimal? price = null, int sortOrder = 0)
    {
        MenuCategoryId = menuCategoryId;
        Name = name;
        Description = description;
        Price = price;
        SortOrder = sortOrder;
        IsAvailable = true;
    }

    public void Update(string name, string? description, decimal? price,
        decimal? discountedPrice, string? discountLabel,
        bool isRecommended, bool isNew, bool isBestSeller,
        bool isAvailable, int sortOrder)
    {
        Name = name;
        Description = description;
        Price = price;
        DiscountedPrice = discountedPrice;
        DiscountLabel = discountLabel;
        IsRecommended = isRecommended;
        IsNew = isNew;
        IsBestSeller = isBestSeller;
        IsAvailable = isAvailable;
        SortOrder = sortOrder;
        UpdatedAt = System.DateTime.UtcNow;
    }

    public void SetImage(string? imageUrl)
    {
        ImageUrl = imageUrl;
        UpdatedAt = System.DateTime.UtcNow;
    }

    public void SetAvailability(bool isAvailable)
    {
        IsAvailable = isAvailable;
        UpdatedAt = System.DateTime.UtcNow;
    }

    public void SetSizes(string? sizesJson)
    {
        SizesJson = sizesJson;
        UpdatedAt = System.DateTime.UtcNow;
    }

    /// <summary>السعر الفعلي المعروض (بعد الخصم لو موجود)</summary>
    public decimal? EffectivePrice => DiscountedPrice ?? Price;

    /// <summary>هل فيه خصم فعلي؟</summary>
    public bool HasDiscount => DiscountedPrice.HasValue && Price.HasValue && DiscountedPrice < Price;
}
