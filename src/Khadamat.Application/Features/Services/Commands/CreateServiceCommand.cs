using MediatR;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace Khadamat.Application.Features.Services.Commands;

public record CreateServiceCommand : IRequest<int>
{
    public int? MainCategoryId { get; set; }
    public int? CategoryId { get; set; }
    
    public int? SubCategoryId { get; set; }
    
    [Required(ErrorMessage = "الرجاء اختيار المدينة")]
    [Range(1, int.MaxValue, ErrorMessage = "الرجاء اختيار المدينة")]
    public int? CityId { get; set; }
    
    [Required(ErrorMessage = "اسم النشاط مطلوب")]
    [StringLength(100, MinimumLength = 2, ErrorMessage = "الاسم يجب أن يكون بين حرفين و 100 حرف")]
    public string Title { get; set; } = string.Empty;
    
    [StringLength(2000, ErrorMessage = "الوصف يجب ألا يتجاوز 2000 حرف")]
    public string Description { get; set; } = string.Empty;
    
    public string Address { get; set; } = string.Empty;
    
    public decimal? Price { get; set; }
    public string? Specialization { get; set; }
    public int? SpecializationId { get; set; }
    public string Location { get; set; } = string.Empty;
    public List<string> Images { get; set; } = new List<string>();
    public List<string> MenuImages { get; set; } = new List<string>();
    
    // Contact Information
    public string? Phone1 { get; set; }
    public string? Phone2 { get; set; }
    public string? WhatsApp { get; set; }
    public string? Facebook { get; set; }
    public string? FacebookVideoUrl { get; set; }
    public List<Khadamat.Application.DTOs.ServiceCategoryLinkDto>? CategoryLinks { get; set; }
    public string? Telegram { get; set; }
    
    // Working Hours
    public string? WorkDays { get; set; }
    public string? WorkHours { get; set; }
    
    public string? YouTubeUrl { get; set; }
    
    // Set by Controller from Claims or Admin Selection
    public string UserId { get; set; } = string.Empty;
    public int? ProviderProfileId { get; set; }
    public bool AutoApprove { get; set; }
}
