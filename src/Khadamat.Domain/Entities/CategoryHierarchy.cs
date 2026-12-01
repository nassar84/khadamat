using System.Collections.Generic;
using Khadamat.Domain.Enums;

namespace Khadamat.Domain.Entities;

public class MainCategory : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public string Icon { get; set; } = string.Empty;
    public string? ImageUrl { get; set; }
    public string Color { get; set; } = string.Empty;
    public int DisplayOrder { get; set; }
    public ServiceInteractionMode? DefaultInteractionMode { get; set; }
    
    public virtual ICollection<Category> Categories { get; set; } = new List<Category>();

    public MainCategory() { }
    public MainCategory(string name, string icon, string color, int displayOrder)
    {
        Name = name;
        Icon = icon;
        Color = color;
        DisplayOrder = displayOrder;
    }

    public void Update(string name, string icon, string color, int displayOrder, string? imageUrl = null)
    {
        Name = name;
        Icon = icon;
        Color = color;
        DisplayOrder = displayOrder;
        ImageUrl = imageUrl;
        UpdatedAt = System.DateTime.UtcNow;
    }
}

public class Category : BaseEntity
{
    public int MainCategoryId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? ImageUrl { get; set; }
    public int DisplayOrder { get; set; }
    public ServiceInteractionMode? DefaultInteractionMode { get; set; }
    
    public virtual MainCategory MainCategory { get; set; } = null!;
    public virtual ICollection<SubCategory> SubCategories { get; set; } = new List<SubCategory>();
    public virtual ICollection<Service> Services { get; set; } = new List<Service>();

    public Category() { }
    public Category(string name, int mainCategoryId, string? imageUrl = null, int displayOrder = 0)
    {
        Name = name;
        MainCategoryId = mainCategoryId;
        ImageUrl = imageUrl;
        DisplayOrder = displayOrder;
    }

    public void Update(string name, int mainCategoryId, string? imageUrl = null, int displayOrder = 0)
    {
        Name = name;
        MainCategoryId = mainCategoryId;
        ImageUrl = imageUrl;
        DisplayOrder = displayOrder;
        UpdatedAt = System.DateTime.UtcNow;
    }
}

public class SubCategory : BaseEntity
{
    public int CategoryId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? ImageUrl { get; set; }
    public int DisplayOrder { get; set; }
    
    public virtual Category Category { get; set; } = null!;
    public virtual ICollection<Service> Services { get; set; } = new List<Service>();

    public SubCategory() { }
    public SubCategory(string name, int categoryId, string? imageUrl = null, int displayOrder = 0)
    {
        Name = name;
        CategoryId = categoryId;
        ImageUrl = imageUrl;
        DisplayOrder = displayOrder;
    }

    public void Update(string name, int categoryId, string? imageUrl = null, int displayOrder = 0)
    {
        Name = name;
        CategoryId = categoryId;
        ImageUrl = imageUrl;
        DisplayOrder = displayOrder;
        UpdatedAt = System.DateTime.UtcNow;
    }
}
