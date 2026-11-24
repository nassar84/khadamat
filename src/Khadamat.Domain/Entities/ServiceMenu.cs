using System.Collections.Generic;

namespace Khadamat.Domain.Entities;

/// <summary>
/// قائمة المنتجات/الخدمات لكل خدمة (مثل: منيو المطعم، قائمة أسعار الخدمة)
/// </summary>
public class ServiceMenu : BaseEntity
{
    public int ServiceId { get; private set; }
    public string? Description { get; private set; }
    public bool IsActive { get; private set; } = true;

    // Navigation
    public virtual Service? Service { get; private set; }
    public virtual ICollection<MenuCategory> Categories { get; private set; } = new List<MenuCategory>();

    protected ServiceMenu() { }

    public ServiceMenu(int serviceId, string? description = null)
    {
        ServiceId = serviceId;
        Description = description;
        IsActive = true;
    }

    public void Update(string? description, bool isActive)
    {
        Description = description;
        IsActive = isActive;
        UpdatedAt = System.DateTime.UtcNow;
    }
}
