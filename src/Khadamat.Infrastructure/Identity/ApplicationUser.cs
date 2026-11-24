using Microsoft.AspNetCore.Identity;
using Khadamat.Domain.Enums;
using Khadamat.Domain.Entities;
using System;

namespace Khadamat.Infrastructure.Identity;

public class ApplicationUser : IdentityUser
{
    public string FullName { get; set; } = string.Empty;
    public string? WhatsApp { get; set; }
    public UserRole Role { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsProvider { get; set; }
    public bool IsVerified { get; set; }
    public string? ProfileImageUrl { get; set; }
    public string? Gender { get; set; } // "Male", "Female", or null
    public string? Bio { get; set; }
    public string? WebsiteUrl { get; set; }
    public string? InstagramUrl { get; set; }
    public string? TwitterUrl { get; set; }
    public string? FacebookUrl { get; set; }
    public string? LinkedInUrl { get; set; }
    public string? TikTokUrl { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    
    // Soft Delete
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAt { get; set; }
    public string? DeletedBy { get; set; }

    public int? CityId { get; set; }
    public virtual City? City { get; set; }

    // Unified Account: One-to-One link to ProviderProfile
    public virtual ProviderProfile? ProviderProfile { get; set; }

    // Marketplace Listings
    public virtual ICollection<MarketplaceItem> MarketplaceItems { get; set; } = new List<MarketplaceItem>();

    // Refresh Token Support
    public string? RefreshToken { get; set; }
    public DateTime? RefreshTokenExpiryTime { get; set; }
}
