using System.Collections.Generic;
using Khadamat.Domain.Enums;

namespace Khadamat.Application.DTOs;

public class MainCategoryDto
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Icon { get; set; } = string.Empty;
    public string? ImageUrl { get; set; }
    public string Color { get; set; } = string.Empty;
    public int DisplayOrder { get; set; }
    public ServiceInteractionMode? DefaultInteractionMode { get; set; }
}

public class CategoryDto
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public int MainCategoryId { get; set; }
    public string? MainCategoryName { get; set; }
    public string? ImageUrl { get; set; }
    public string? MainCategoryImageUrl { get; set; }
    public int DisplayOrder { get; set; }
    public ServiceInteractionMode? DefaultInteractionMode { get; set; }
}

public class SubCategoryDto
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public int CategoryId { get; set; }
    public string? CategoryName { get; set; }
    public int MainCategoryId { get; set; }
    public string? MainCategoryName { get; set; }
    public string? ImageUrl { get; set; }
    public string? CategoryImageUrl { get; set; }
    public string? MainCategoryImageUrl { get; set; }
    public int DisplayOrder { get; set; }
}
