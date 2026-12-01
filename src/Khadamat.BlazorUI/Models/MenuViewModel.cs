namespace Khadamat.BlazorUI.Models;

// ── View Models للقائمة (Menu) ──────────────────────────────────────────────

public class ServiceMenuViewModel
{
    public int Id { get; set; }
    public int ServiceId { get; set; }
    public string? Description { get; set; }
    public bool IsActive { get; set; }
    public List<MenuCategoryViewModel> Categories { get; set; } = new();
}

public class MenuCategoryViewModel
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? Icon { get; set; }
    public int SortOrder { get; set; }
    public bool IsVisible { get; set; } = true;
    public List<MenuItemViewModel> Items { get; set; } = new();
}

public class MenuItemViewModel
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }

    public decimal? Price { get; set; }
    public decimal? DiscountedPrice { get; set; }
    public string? DiscountLabel { get; set; }
    public decimal? EffectivePrice { get; set; }
    public bool HasDiscount { get; set; }

    public bool IsRecommended { get; set; }
    public bool IsNew { get; set; }
    public bool IsBestSeller { get; set; }
    public bool IsAvailable { get; set; } = true;
    public string? ImageUrl { get; set; }
    public int SortOrder { get; set; }

    public List<MenuItemSizeViewModel> Sizes { get; set; } = new();
    public MenuItemOfferViewModel? Offer { get; set; }

    public bool HasSizes => Sizes != null && Sizes.Count > 0;

    public bool HasMultiplePrices => Sizes != null &&
        Sizes.Select(s => s.EffectivePrice).Where(p => p.HasValue).Distinct().Count() > 1;

    private MenuItemSizeViewModel? MinPricedSize => HasSizes
        ? Sizes.Where(s => s.EffectivePrice.HasValue).OrderBy(s => s.EffectivePrice!.Value).FirstOrDefault() ?? Sizes.FirstOrDefault()
        : null;

    public decimal? DisplayEffectivePrice => MinPricedSize != null ? MinPricedSize.EffectivePrice : EffectivePrice;
    public decimal? DisplayOriginalPrice => MinPricedSize != null ? MinPricedSize.Price : Price;
    public bool DisplayHasDiscount => MinPricedSize != null ? MinPricedSize.HasDiscount : HasDiscount;

    public decimal? SavingsAmount => DisplayHasDiscount && DisplayOriginalPrice.HasValue && DisplayEffectivePrice.HasValue
        ? DisplayOriginalPrice.Value - DisplayEffectivePrice.Value
        : null;

    public string SavingsDisplay => SavingsAmount.HasValue && SavingsAmount.Value > 0
        ? $"وفر {SavingsAmount.Value:0.##} ج"
        : "";

    // Helper: نص السعر للعرض
    public string PriceDisplay => DisplayEffectivePrice.HasValue
        ? (HasMultiplePrices ? $"يبدأ من {DisplayEffectivePrice:0.##} ج" : $"{DisplayEffectivePrice:0.##} ج")
        : "بالاتفاق";

    public string OriginalPriceDisplay => DisplayOriginalPrice.HasValue ? $"{DisplayOriginalPrice:0.##} ج" : "";
}

public class MenuItemSizeViewModel
{
    public string Name { get; set; } = string.Empty;
    public decimal? Price { get; set; }
    public decimal? DiscountedPrice { get; set; }

    public decimal? EffectivePrice => DiscountedPrice ?? Price;
    public bool HasDiscount => DiscountedPrice.HasValue && Price.HasValue && DiscountedPrice < Price;
    public decimal? SavingsAmount => HasDiscount ? (Price!.Value - DiscountedPrice!.Value) : null;
    public string SavingsDisplay => SavingsAmount.HasValue && SavingsAmount.Value > 0 ? $"وفر {SavingsAmount.Value:0.##} ج" : "";
    public string PriceDisplay => EffectivePrice.HasValue ? $"{EffectivePrice:0.##} ج" : "بالاتفاق";
    public string OriginalPriceDisplay => Price.HasValue ? $"{Price:0.##} ج" : "";
}

public class MenuItemOfferViewModel
{
    public string OfferTitle { get; set; } = string.Empty;
    public DateTime? StartsAt { get; set; }
    public DateTime? ExpiresAt { get; set; }
    public int? MaxQuantity { get; set; }
    public int QuantitySold { get; set; }
    public int? RemainingQuantity { get; set; }
    public bool IsCurrentlyActive { get; set; }

    // TimeRemaining للعد التنازلي
    public TimeSpan? TimeRemaining => ExpiresAt.HasValue
        ? ExpiresAt.Value - DateTime.UtcNow
        : null;
}

// ── Request Models (للإرسال للـ API) ─────────────────────────────────────────

public class SaveMenuRequest
{
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
}

public class SaveCategoryRequest
{
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? Icon { get; set; }
    public int SortOrder { get; set; }
    public bool IsVisible { get; set; } = true;
}

public class SaveMenuItemRequest
{
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public decimal? Price { get; set; }
    public decimal? DiscountedPrice { get; set; }
    public string? DiscountLabel { get; set; }
    public bool IsRecommended { get; set; }
    public bool IsNew { get; set; }
    public bool IsBestSeller { get; set; }
    public bool IsAvailable { get; set; } = true;
    public int SortOrder { get; set; }
    public List<MenuItemSizeViewModel> Sizes { get; set; } = new();
}

public class SaveOfferRequest
{
    public string OfferTitle { get; set; } = string.Empty;
    public DateTime? StartsAt { get; set; }
    public DateTime? ExpiresAt { get; set; }
    public int? MaxQuantity { get; set; }
    public bool IsActive { get; set; } = true;
}

public class CropMenuItemImageRequest
{
    public int ItemId { get; set; }
    public string PageImageName { get; set; } = string.Empty;
    public double XPercent { get; set; }
    public double YPercent { get; set; }
    public double WidthPercent { get; set; }
    public double HeightPercent { get; set; }
}

public class CropResult
{
    public bool Success { get; set; }
    public string? ImageUrl { get; set; }
    public string? Message { get; set; }
}
