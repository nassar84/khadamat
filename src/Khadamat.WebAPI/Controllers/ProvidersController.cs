using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Khadamat.Application.Common.Models;
using Khadamat.Application.DTOs;
using Khadamat.Infrastructure.Persistence;
using Khadamat.Domain.Entities;
using System.Security.Claims;

namespace Khadamat.WebAPI.Controllers;

[ApiController]
[Route("v1/providers")]
public class ProvidersController : ControllerBase
{
    private readonly KhadamatDbContext _context;
    private readonly Khadamat.Application.Interfaces.INotificationService _notificationService;

    public ProvidersController(
        KhadamatDbContext context,
        Khadamat.Application.Interfaces.INotificationService notificationService)
    {
        _context = context;
        _notificationService = notificationService;
    }

    [HttpGet("lookup")]
    [Authorize]
    public async Task<IActionResult> GetProvidersLookup()
    {
        var providers = await _context.ProviderProfiles
            .Where(p => !p.IsDeleted)
            .Include(p => p.City)
            .OrderByDescending(p => p.BusinessName.Contains("إدارة خدماوي"))
            .ThenBy(p => p.BusinessName)
            .Select(p => new ProviderLookupDto
            {
                Id = p.Id,
                UserId = p.UserId,
                BusinessName = !string.IsNullOrWhiteSpace(p.BusinessName) ? p.BusinessName : "بدون اسم تجاري",
                ContactNumber = p.ContactNumber,
                CityName = p.City != null ? p.City.City_Name_AR : null,
                Verified = p.Verified
            })
            .ToListAsync();

        return Ok(ApiResponse<List<ProviderLookupDto>>.Succeed(providers));
    }

    [HttpPost("apply")]
    [Authorize]
    public async Task<IActionResult> Apply([FromBody] ApplyProviderDto dto)
    {
        var userId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (string.IsNullOrEmpty(userId)) return Unauthorized();

        var existingProfile = await _context.ProviderProfiles.FirstOrDefaultAsync(p => p.UserId == userId);
        if (existingProfile != null)
        {
            return BadRequest("You have already applied or are already a provider.");
        }

        var profile = new ProviderProfile
        {
            UserId = userId,
            BusinessName = dto.BusinessName,
            Bio = dto.Bio,
            CityId = dto.CityId,
            ContactNumber = dto.ContactNumber,
            WebsiteUrl = dto.WebsiteUrl,
            IdCardImage = dto.IdCardImage,
            CertificateImage = dto.CertificateImage,
            Verified = false,
            CreatedAt = DateTime.UtcNow,
            Photo = "" // Default or handle upload
        };

        _context.ProviderProfiles.Add(profile);
        await _context.SaveChangesAsync();

        try
        {
            var title = "طلب اعتماد مقدم خدمة جديد 👤";
            var msg = $"تقدم «{dto.BusinessName}» بطلب انضمام كمقدم خدمة وينتظر المراجعة والاعتماد.";
            await _notificationService.SendBroadcastAsync(title, msg, "ApprovalRequest", "/admin/approvals", "SuperAdmin", null, null, null);
            await _notificationService.SendBroadcastAsync(title, msg, "ApprovalRequest", "/admin/approvals", "SystemAdmin", null, null, null);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[ProvidersController] Admin notification error: {ex.Message}");
        }

        return Ok(ApiResponse<int>.Succeed(profile.Id));
    }

    [HttpGet("{userId}")]
    public async Task<IActionResult> GetProfile(string userId)
    {
        var profile = await _context.ProviderProfiles
            .Include(p => p.City)
            .FirstOrDefaultAsync(p => p.UserId == userId);

        if (profile == null) return NotFound();

        var dto = new ProviderProfileDto
        {
            Id = profile.Id,
            UserId = profile.UserId,
            BusinessName = profile.BusinessName,
            Bio = profile.Bio,
            Photo = profile.Photo,
            ContactNumber = profile.ContactNumber,
            WebsiteUrl = profile.WebsiteUrl,
            InstagramUrl = profile.InstagramUrl,
            TwitterUrl = profile.TwitterUrl,
            Verified = profile.Verified,
            CityId = profile.CityId,
            CityName = profile.City?.City_Name_AR
        };

        return Ok(dto);
    }

    [HttpPut("profile")]
    [Authorize]
    public async Task<IActionResult> UpdateProfile([FromBody] UpdateProviderProfileRequest dto)
    {
        var userId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (string.IsNullOrEmpty(userId)) return Unauthorized();

        var profile = await _context.ProviderProfiles.FirstOrDefaultAsync(p => p.UserId == userId);
        if (profile == null) return NotFound("Provider profile not found.");

        profile.BusinessName = dto.BusinessName;
        profile.Bio = dto.Bio;
        profile.ContactNumber = dto.ContactNumber;
        profile.WebsiteUrl = dto.WebsiteUrl;
        profile.InstagramUrl = dto.InstagramUrl;
        profile.TwitterUrl = dto.TwitterUrl;
        if (!string.IsNullOrEmpty(dto.Photo)) profile.Photo = dto.Photo;

        await _context.SaveChangesAsync();
        return Ok(ApiResponse<bool>.Succeed(true));
    }
}
