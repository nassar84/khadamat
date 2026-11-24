using System.Collections.Generic;

namespace Khadamat.Domain.Entities;

/// <summary>
/// قسم/مجموعة داخل قائمة المنتجات (مثل: مشويات، فطائر، حلو، مشروبات)
/// </summary>
public class MenuCategory : BaseEntity
{
    public int ServiceMenuId { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public string? Icon { get; private set; }   // إيموجي أو اسم أيقونة
    public int SortOrder { get; private set; }
    public bool IsVisible { get; private set; } = true;

    // Navigation
    public virtual ServiceMenu? ServiceMenu { get; private set; }
    public virtual ICollection<MenuItem> Items { get; private set; } = new List<MenuItem>();

    protected MenuCategory() { }

    public MenuCategory(int serviceMenuId, string name, string? description = null,
        string? icon = null, int sortOrder = 0)
    {
        ServiceMenuId = serviceMenuId;
        Name = name;
        Description = description;
        Icon = icon;
        SortOrder = sortOrder;
        IsVisible = true;
    }

    public void Update(string name, string? description, string? icon, int sortOrder, bool isVisible)
    {
        Name = name;
        Description = description;
        Icon = icon;
        SortOrder = sortOrder;
        IsVisible = isVisible;
        UpdatedAt = System.DateTime.UtcNow;
    }
}
