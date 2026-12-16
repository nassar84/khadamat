using System;
using System.Collections.Generic;
using Khadamat.Domain.Enums;

namespace Khadamat.Application.DTOs;

public class ServiceCategoryLinkDto
{
    public int Id { get; set; }
    public int? MainCategoryId { get; set; }
    public int? CategoryId { get; set; }
    public int? SubCategoryId { get; set; }
    public string? MainCategoryName { get; set; }
    public string? CategoryName { get; set; }
    public string? SubCategoryName { get; set; }
}

public class ServiceDto
{
    public int Id { get; set; }
    public string? UserId { get; set; }
    public int? SubCategoryId { get; set; }
    public int? CategoryId { get; set; }
    public int? CityId { get; set; }
    
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public decimal? Price { get; set; }
    public string Location { get; set; } = string.Empty;
    
    // Contact Information
    public string? Phone1 { get; set; }
    public string? Phone2 { get; set; }
    public string? WhatsApp { get; set; }
    public string? Facebook { get; set; }
    public string? FacebookVideoUrl { get; set; }
    public List<ServiceCategoryLinkDto> CategoryLinks { get; set; } = new();
    public string? Telegram { get; set; }
    
    // Working Hours
    public string? WorkDays { get; set; }
    public string? WorkHours { get; set; }
    
    // Media
    public List<string> Images { get; set; } = new List<string>();
    public List<string> MenuImages { get; set; } = new List<string>();
    public List<ServiceImageDto> ServiceImages { get; set; } = new();
    public string? YouTubeUrl { get; set; }
    
    // Status & Metadata
    public DateTime CreatedAt { get; set; }
    public bool IsApproved { get; set; }
    public bool IsActive { get; set; }
    public int ViewsCount { get; set; }
    public string? Notes { get; set; }
    public string? Specialization { get; set; }
    public int? SpecializationId { get; set; }
    public bool IsProviderSubscriptionActive { get; set; } = true;
    public string? ProviderSubscriptionMessage { get; set; }
    public bool IsProviderVerified { get; set; }

    // Flattened Properties
    public string ProviderName { get; set; } = string.Empty;
    public string? ProviderPhoto { get; set; }
    public string SubCategoryName { get; set; } = string.Empty;
    public string CategoryName { get; set; } = string.Empty;
    public int MainCategoryId { get; set; }
    public string MainCategoryName { get; set; } = string.Empty;
    
    // Location Properties
    public string? CityName { get; set; }
    public string? CityNameEn { get; set; }
    public int? GovernorateId { get; set; }
    public string? GovernorateName { get; set; }
    public string? GovernorateNameEn { get; set; }

    // Rich Details (Added)
    public double Rating { get; set; }
    public int RatersCount { get; set; }
    public int LikesCount { get; set; }
    public bool IsFavorite { get; set; }
    public List<ReviewDto> Reviews { get; set; } = new();
    public List<PostDto> Posts { get; set; } = new();

    // Parent/Grandparent category image paths
    public string? SubCategoryImageUrl { get; set; }
    public string? CategoryImageUrl { get; set; }
    public string? MainCategoryImageUrl { get; set; }

    // Government Service Flag
    private bool? _isGovernment;
    public bool IsGovernment
    {
        get => _isGovernment ?? (
            MainCategoryId == 10 ||
            (!string.IsNullOrEmpty(MainCategoryName) && (MainCategoryName.Contains("حكوم") || MainCategoryName.Contains("gov", StringComparison.OrdinalIgnoreCase))) ||
            (!string.IsNullOrEmpty(CategoryName) && (CategoryName.Contains("حكوم") || CategoryName.Contains("gov", StringComparison.OrdinalIgnoreCase))) ||
            (!string.IsNullOrEmpty(SubCategoryName) && (SubCategoryName.Contains("حكوم") || SubCategoryName.Contains("gov", StringComparison.OrdinalIgnoreCase)))
        );
        set => _isGovernment = value;
    }

    // Service Interaction Mode (Menu/Order vs Appointment Booking vs Both vs InfoOnly)
    public ServiceInteractionMode? InteractionMode { get; set; }
    public ServiceInteractionMode? CategoryDefaultInteractionMode { get; set; }
    public ServiceInteractionMode? MainCategoryDefaultInteractionMode { get; set; }

    public ServiceInteractionMode EffectiveInteractionMode
    {
        get
        {
            if (IsGovernment) return ServiceInteractionMode.InfoOnly;
            if (InteractionMode.HasValue) return InteractionMode.Value;
            if (CategoryDefaultInteractionMode.HasValue) return CategoryDefaultInteractionMode.Value;
            if (MainCategoryDefaultInteractionMode.HasValue) return MainCategoryDefaultInteractionMode.Value;

            // Smart auto-classification by category/subcategory/main-category names
            var combined = $"{MainCategoryName} {CategoryName} {SubCategoryName}".ToLowerInvariant();
            string[] bookingKeywords =
            {
                "طب", "دكتور", "أطباء", "اطباء", "عياد", "صح", "صيدل", "علاج", "أسنان", "اسنان",
                "محام", "قانون", "استشار", "محاسب",
                "مدرس", "تعليم", "معلم", "دروس", "أكاديم", "اكاديم", "تدريب", "كورس",
                "حرف", "صنايع", "سباك", "كهرب", "نجار", "تكييف", "نقاش", "ميكانيك", "صيانة", "تصليح", "حداد", "ألوميتال", "الوميتال", "سيراميك",
                "تجميل", "حلاق", "كوافير", "مصور", "تصوير", "هندس",
                "doctor", "clinic", "health", "lawyer", "legal", "teacher", "tutor", "salon", "repair", "maintenance", "craft"
            };
            foreach (var kw in bookingKeywords)
            {
                if (combined.Contains(kw, StringComparison.OrdinalIgnoreCase))
                {
                    return ServiceInteractionMode.AppointmentBooking;
                }
            }

            return ServiceInteractionMode.MenuOrder;
        }
    }

    public bool SupportsMenu => EffectiveInteractionMode == ServiceInteractionMode.MenuOrder || EffectiveInteractionMode == ServiceInteractionMode.Both;
    public bool SupportsBooking => EffectiveInteractionMode == ServiceInteractionMode.AppointmentBooking || EffectiveInteractionMode == ServiceInteractionMode.Both;
}

public class ServiceCreateDto
{
    public int SubCategoryId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public decimal? Price { get; set; }
    public string? Specialization { get; set; }
    public int? SpecializationId { get; set; }
    public string Location { get; set; } = string.Empty;
    public List<string> Images { get; set; } = new List<string>();
    public List<string> MenuImages { get; set; } = new List<string>();
    public string? YouTubeUrl { get; set; }
}

public class ServiceImageDto
{
    public int Id { get; set; }
    public string ImageUrl { get; set; } = string.Empty;
    public int DisplayOrder { get; set; }
    public bool IsMain { get; set; }
    public bool IsMenu { get; set; }
}

public class ReviewDto
{
    public int Id { get; set; }
    public string? UserId { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string? UserAvatar { get; set; }
    public int Rating { get; set; }
    public string Comment { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
}

public class PostDto
{
    public int Id { get; set; }
    public string Content { get; set; } = string.Empty;
    public string? ImageUrl { get; set; }
    public DateTime CreatedAt { get; set; }
    public int LikesCount { get; set; }
    public int CommentsCount { get; set; }
    public List<CommentDto> Comments { get; set; } = new();
}

public class CommentDto
{
    public int Id { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
}

public class PublicPostDto
{
    public int Id { get; set; }
    public string Content { get; set; } = string.Empty;
    public string? ImageUrl { get; set; }
    public DateTime CreatedAt { get; set; }
    public int LikesCount { get; set; }
    public int CommentsCount { get; set; }
    public int ProviderId { get; set; }
    public string ProviderName { get; set; } = string.Empty;
    public string? ProviderPhoto { get; set; }
    public int? ServiceId { get; set; }
}

public class ServiceEditRequestDto
{
    public int Id { get; set; }
    public int ServiceId { get; set; }
    public string ServiceName { get; set; } = string.Empty;
    public string RequesterId { get; set; } = string.Empty;
    public string RequesterName { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    
    // Current Values
    public string CurrentName { get; set; } = string.Empty;
    public string CurrentDescription { get; set; } = string.Empty;
    public string CurrentAddress { get; set; } = string.Empty;
    public decimal? CurrentPrice { get; set; }
    public string? CurrentPhone1 { get; set; }
    public string? CurrentPhone2 { get; set; }
    public string? CurrentWhatsApp { get; set; }

    // Proposed Values
    public string? ProposedName { get; set; }
    public string? ProposedDescription { get; set; }
    public string? ProposedAddress { get; set; }
    public decimal? ProposedPrice { get; set; }
    public string? ProposedPhone1 { get; set; }
    public string? ProposedPhone2 { get; set; }
    public string? ProposedWhatsApp { get; set; }
    
    public string Status { get; set; } = "Pending";
    public string? AdminNotes { get; set; }
    public string? ProviderNotes { get; set; }
    public DateTime CreatedAt { get; set; }

    // Approval status
    public bool ApprovedName { get; set; }
    public bool ApprovedDescription { get; set; }
    public bool ApprovedAddress { get; set; }
    public bool ApprovedPrice { get; set; }
    public bool ApprovedPhone1 { get; set; }

    // Logic context
    public bool HasOwner { get; set; }
    public string? OwnerUserId { get; set; }
}

public class ServicePhoneLookupDto
{
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? CategoryName { get; set; }
    public string? SubCategoryName { get; set; }
    public string? MainCategoryName { get; set; }
    public string? CityName { get; set; }
    public string? GovernorateName { get; set; }
    public string? ProviderName { get; set; }
    public string? Phone1 { get; set; }
    public string? WhatsApp { get; set; }
    public bool IsApproved { get; set; }
    public DateTime CreatedAt { get; set; }
    public string? ImageUrl { get; set; }
}

public class ServiceAssignmentResultDto
{
    public int ServiceId { get; set; }
    public string ServiceTitle { get; set; } = string.Empty;
    public bool IsNewUser { get; set; }
    public string? UserId { get; set; }
    public string? UserName { get; set; }
    public string? PhoneNumber { get; set; }
    public string? DefaultPassword { get; set; }
    public string? ServiceUrl { get; set; }
    public string? WhatsAppUrl { get; set; }
    public string? MessageText { get; set; }
}
