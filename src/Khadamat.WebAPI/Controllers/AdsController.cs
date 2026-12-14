using Microsoft.AspNetCore.Mvc;
using System.Collections.Generic;
using System.Threading.Tasks;
using Khadamat.Application.Common.Models;
using Khadamat.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Khadamat.Domain.Entities;
using Khadamat.Application.DTOs;
using Microsoft.AspNetCore.Authorization;
using System.Linq;
using System;
using Khadamat.Infrastructure.Services;
using System.IO;

namespace Khadamat.WebAPI.Controllers;

[ApiController]
[Route("v1/ads")]
public class AdsController : ControllerBase
{
    private readonly KhadamatDbContext _context;
    private readonly IWebHostEnvironment _env;
    private readonly Khadamat.Application.Interfaces.IImageStorageService _imageStorage;

    public AdsController(KhadamatDbContext context, IWebHostEnvironment env, Khadamat.Application.Interfaces.IImageStorageService imageStorage)
    {
        _context = context;
        _env = env;
        _imageStorage = imageStorage;
    }

    // Public Endpoint: Get active ads for slider or specific placement
    [HttpGet("placements/{placement}")]
    public async Task<IActionResult> GetAdsByPlacement(string placement)
    {
        var now = DateTime.UtcNow;
        var today = now.Date;
        var ads = await _context.Ads
            .Where(a => !a.IsDeleted && a.Approved && a.Placement == placement && 
                        a.StartDate.Date <= today && a.EndDate.Date >= today)
            .OrderBy(a => a.DisplayOrder)
            .Select(a => new EnhancedAdDto
            {
                Id = a.Id,
                Title = a.Title,
                Description = a.Description,
                AdType = a.AdType,
                ImageUrl = a.ImagePath,
                Images = a.AdImages.Where(i => !i.IsDeleted).OrderBy(i => i.DisplayOrder).Select(i => new AdImageItemDto
                {
                    Id = i.Id,
                    ImageUrl = i.ImagePath,
                    DisplayOrder = i.DisplayOrder,
                    PriorityPoints = i.PriorityPoints
                }).ToList(),
                VideoUrl = a.VideoUrl,
                TextContent = a.TextContent,
                TargetUrl = a.RedirectUrl,
                ServiceId = a.ServiceID,
                TargetCategories = a.CategoryID.HasValue ? a.CategoryID.ToString() : null,
                TargetKeywords = a.TargetKeywords,
                Placement = a.Placement,
                DisplayOrder = a.DisplayOrder,
                StartDate = a.StartDate,
                EndDate = a.EndDate,
                IsActive = true,
                ViewCount = a.Views,
                ClickCount = a.Clicks,
                ShowText = a.ShowText,
                ShowImage = a.ShowImage
            })
            .ToListAsync();
        
        return Ok(ApiResponse<List<EnhancedAdDto>>.Succeed(ads));
    }

    [HttpGet("slider")]
    public async Task<IActionResult> GetSliderAds()
    {
        return await GetAdsByPlacement("Slider");
    }

    // Admin APIs
    [HttpGet]
    [Authorize(Policy = "RequireAdmin")]
    public async Task<IActionResult> GetAllAds()
    {
        var ads = await (from a in _context.Ads.Where(a => !a.IsDeleted)
                         join u in _context.Users on a.UserCreated equals u.Id into userGroup
                         from u in userGroup.DefaultIfEmpty()
                         join s in _context.Services on a.ServiceID equals s.Id into serviceGroup
                         from s in serviceGroup.DefaultIfEmpty()
                         orderby a.CreatedAt descending
                         select new EnhancedAdDto
                         {
                             Id = a.Id,
                             Title = a.Title,
                             Description = a.Description,
                             AdType = a.AdType,
                             ImageUrl = a.ImagePath,
                             VideoUrl = a.VideoUrl,
                             TextContent = a.TextContent,
                             TargetUrl = a.RedirectUrl,
                             ServiceId = a.ServiceID,
                             TargetCategories = a.CategoryID.HasValue ? a.CategoryID.ToString() : null,
                             TargetSubCategories = a.SubCategoryID.HasValue ? a.SubCategoryID.ToString() : null,
                             TargetKeywords = a.TargetKeywords,
                             Placement = a.Placement,
                             DisplayOrder = a.DisplayOrder,
                             StartDate = a.StartDate,
                             EndDate = a.EndDate,
                             IsActive = a.Approved,
                             ViewCount = a.Views,
                             ClickCount = a.Clicks,
                             CreatedAt = a.CreatedAt,
                             TargetGovernorates = a.TargetGovernorates,
                             TargetCities = a.TargetCities,
                             TargetServices = a.TargetServices,
                             TargetUserGender = a.TargetUserGender,
                             TargetDays = a.TargetDays,
                             TargetMonths = a.TargetMonths,
                             TargetTimeStart = a.TargetTimeStart,
                             TargetTimeEnd = a.TargetTimeEnd,
                             TargetDeepSubCategories = a.TargetDeepSubCategories,
                             AmountPaid = a.AmountPaid,
                             CreatedBy = a.UserCreated,
                             AdvertiserName = u != null ? u.FullName : (s != null ? s.Name : null),
                             ShowText = a.ShowText,
                             ShowImage = a.ShowImage
                         }).ToListAsync();

        return Ok(ApiResponse<List<EnhancedAdDto>>.Succeed(ads));
    }

    [HttpGet("{id}")]
    [Authorize(Policy = "RequireAdmin")]
    public async Task<IActionResult> GetAdById(int id)
    {
        var ad = await _context.Ads.Include(a => a.AdImages).FirstOrDefaultAsync(a => a.Id == id);
        if (ad == null || ad.IsDeleted) return NotFound();

        string? advertiserName = null;
        if (!string.IsNullOrEmpty(ad.UserCreated))
        {
            var user = await _context.Users.FindAsync(ad.UserCreated);
            advertiserName = user?.FullName;
        }

        var dto = new EnhancedAdDto
        {
            Id = ad.Id,
            Title = ad.Title,
            Description = ad.Description,
            AdType = ad.AdType,
            ImageUrl = ad.ImagePath,
            VideoUrl = ad.VideoUrl,
            TextContent = ad.TextContent,
            TargetUrl = ad.RedirectUrl,
            ServiceId = ad.ServiceID,
            TargetCategories = ad.CategoryID.HasValue ? ad.CategoryID.ToString() : null,
            TargetSubCategories = ad.SubCategoryID.HasValue ? ad.SubCategoryID.ToString() : null,
            Placement = ad.Placement,
            DisplayOrder = ad.DisplayOrder,
            StartDate = ad.StartDate,
            EndDate = ad.EndDate,
            IsActive = ad.Approved,
            TargetKeywords = ad.TargetKeywords,
            ViewCount = ad.Views,
            ClickCount = ad.Clicks,
            CreatedAt = ad.CreatedAt,
            TargetGovernorates = ad.TargetGovernorates,
            TargetCities = ad.TargetCities,
            TargetServices = ad.TargetServices,
            TargetUserGender = ad.TargetUserGender,
            TargetDays = ad.TargetDays,
            TargetMonths = ad.TargetMonths,
            TargetTimeStart = ad.TargetTimeStart,
            TargetTimeEnd = ad.TargetTimeEnd,
            TargetDeepSubCategories = ad.TargetDeepSubCategories,
            AmountPaid = ad.AmountPaid,
            CreatedBy = ad.UserCreated,
            AdvertiserName = advertiserName,
            ShowText = ad.ShowText,
            ShowImage = ad.ShowImage
        };

        return Ok(ApiResponse<EnhancedAdDto>.Succeed(dto));
    }

    [HttpPost]
    [Authorize(Policy = "RequireAdmin")]
    public async Task<IActionResult> CreateAd([FromBody] EnhancedAdDto dto)
    {
        // Parse category IDs
        int? categoryId = null;
        if (int.TryParse(dto.TargetCategories, out int cid)) categoryId = cid;

        int? subCategoryId = null;
        if (int.TryParse(dto.TargetSubCategories, out int scid)) subCategoryId = scid;

        var ad = new Ad(
            dto.Title, 
            dto.Description ?? "", 
            dto.StartDate ?? DateTime.UtcNow, 
            dto.EndDate ?? DateTime.UtcNow.AddMonths(1),
            dto.AdType ?? "Image",
            null, // ActivityId
            categoryId,
            subCategoryId,
            dto.ServiceId // Linked service ID
        );

        ad.UpdateDetails(
            dto.Title,
            dto.Description ?? "",
            dto.StartDate ?? DateTime.UtcNow,
            dto.EndDate ?? DateTime.UtcNow.AddMonths(1),
            dto.TargetUrl,
            dto.Placement,
            null, // City
            null, // Governorate
            dto.VideoUrl,
            dto.TextContent,
            dto.TargetKeywords,
            dto.AdType,
            dto.TargetGovernorates,
            dto.TargetCities,
            dto.TargetServices,
            dto.TargetDeepSubCategories,
            dto.TargetUserGender,
            dto.TargetDays,
            dto.TargetMonths,
            dto.TargetTimeStart,
            dto.TargetTimeEnd,
            categoryId,
            subCategoryId,
            dto.ServiceId, // Linked service ID
            dto.AmountPaid
        );

        // Determine owner (advertiser)
        var currentAdminId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        string? ownerId = null;
        if (!string.IsNullOrWhiteSpace(dto.CreatedBy))
        {
            ownerId = dto.CreatedBy;
        }
        else if (dto.ServiceId.HasValue)
        {
            var svc = await _context.Services.FindAsync(dto.ServiceId.Value);
            if (svc != null && !string.IsNullOrEmpty(svc.UserCreated))
            {
                ownerId = svc.UserCreated;
            }
        }
        
        if (string.IsNullOrEmpty(ownerId))
        {
            ownerId = currentAdminId;
        }

        ad.SetOwner(ownerId);
        ad.SetDisplayOptions(dto.ShowImage, dto.ShowText);

        if (dto.IsActive) ad.Approve(); else ad.Reject();

        int orderToSet = dto.DisplayOrder;
        if (orderToSet <= 0)
        {
            var maxExisting = await _context.Ads
                .Where(a => !a.IsDeleted && a.Placement == dto.Placement)
                .MaxAsync(a => (int?)a.DisplayOrder) ?? 0;
            orderToSet = maxExisting + 1;
        }
        ad.SetDisplayOrder(orderToSet);
        
        _context.Ads.Add(ad);
        await _context.SaveChangesAsync(); // Save first to get ad.Id

        if (!string.IsNullOrEmpty(dto.ImageBase64))
        {
            var imageUrl = await SaveImage(dto.ImageBase64, ad.Id);
            ad.SetMainImage(imageUrl);
            await _context.SaveChangesAsync();
        }
        else if (!string.IsNullOrEmpty(dto.ImageUrl))
        {
            var cleanFilename = ImageNamingHelper.ExtractFileName(dto.ImageUrl);
            if (cleanFilename != null && (cleanFilename.StartsWith("http", StringComparison.OrdinalIgnoreCase) || cleanFilename.StartsWith("hero-gradient", StringComparison.OrdinalIgnoreCase)))
            {
                ad.SetMainImage(cleanFilename);
            }
            else
            {
                var targetPrefix = $"ad_{ad.Id}_{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}";
                var finalName = ImageNamingHelper.RenameImage(cleanFilename, "ads", targetPrefix);
                ad.SetMainImage(finalName ?? cleanFilename);
            }
            await _context.SaveChangesAsync();
        }

        if (dto.Images != null && dto.Images.Any())
        {
            for (int idx = 0; idx < dto.Images.Count; idx++)
            {
                var imgItem = dto.Images[idx];
                string? savedPath = null;
                if (!string.IsNullOrEmpty(imgItem.ImageBase64))
                {
                    savedPath = await SaveImage(imgItem.ImageBase64, ad.Id, idx);
                }
                else if (!string.IsNullOrEmpty(imgItem.ImageUrl))
                {
                    savedPath = ImageNamingHelper.ExtractFileName(imgItem.ImageUrl) ?? imgItem.ImageUrl;
                }

                if (!string.IsNullOrEmpty(savedPath))
                {
                    ad.AddImage(savedPath, idx, imgItem.PriorityPoints > 0 ? imgItem.PriorityPoints : 1);
                }
            }
            if (string.IsNullOrEmpty(ad.ImagePath) && ad.AdImages.Any())
            {
                ad.SetMainImage(ad.AdImages.First().ImagePath);
            }
            await _context.SaveChangesAsync();
        }
        
        return Ok(ApiResponse<int>.Succeed(ad.Id));
    }

    private async Task<string> SaveImage(string base64Data, int adId, int index = 0)
    {
        try
        {
            var fileName = $"ad_{adId}_{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}_{index}.jpg";
            var filePath = _imageStorage.GetFilePath("ads", fileName);

            var data = base64Data.Contains(",") ? base64Data.Split(',')[1] : base64Data;
            var bytes = Convert.FromBase64String(data);
            await System.IO.File.WriteAllBytesAsync(filePath, bytes);

            return fileName; // Return ONLY the filename!
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error saving ad image: {ex.Message}");
            return "default-ad.png"; // Return only the filename!
        }
    }

    [HttpPut("{id}")]
    [Authorize(Policy = "RequireAdmin")]
    public async Task<IActionResult> UpdateAd(int id, [FromBody] EnhancedAdDto dto)
    {
        var ad = await _context.Ads.Include(a => a.AdImages).FirstOrDefaultAsync(a => a.Id == id);
        if (ad == null || ad.IsDeleted) return NotFound();

        int? categoryId = int.TryParse(dto.TargetCategories, out int cid2) ? cid2 : null;
        int? subCategoryId = int.TryParse(dto.TargetSubCategories, out int scid2) ? scid2 : null;

        ad.UpdateDetails(
            dto.Title,
            dto.Description ?? "",
            dto.StartDate ?? DateTime.UtcNow,
            dto.EndDate ?? DateTime.UtcNow.AddMonths(1),
            dto.TargetUrl,
            dto.Placement,
            null,
            null,
            dto.VideoUrl,
            dto.TextContent,
            dto.TargetKeywords,
            dto.AdType,
            dto.TargetGovernorates,
            dto.TargetCities,
            dto.TargetServices,
            dto.TargetDeepSubCategories,
            dto.TargetUserGender,
            dto.TargetDays,
            dto.TargetMonths,
            dto.TargetTimeStart,
            dto.TargetTimeEnd,
            categoryId,
            subCategoryId,
            dto.ServiceId, // Fixed: Pass dto.ServiceId
            dto.AmountPaid
        );

        if (!string.IsNullOrWhiteSpace(dto.CreatedBy))
        {
            ad.SetOwner(dto.CreatedBy);
        }
        else if (dto.ServiceId.HasValue && string.IsNullOrEmpty(ad.UserCreated))
        {
            var svc = await _context.Services.FindAsync(dto.ServiceId.Value);
            if (svc != null && !string.IsNullOrEmpty(svc.UserCreated))
            {
                ad.SetOwner(svc.UserCreated);
            }
        }

        if (!string.IsNullOrEmpty(dto.ImageBase64))
        {
            // Delete old file
            var currentFilename = ImageNamingHelper.ExtractFileName(ad.ImagePath);
            if (!string.IsNullOrEmpty(currentFilename))
            {
                _imageStorage.DeleteFile("ads", currentFilename);
            }

            var imageUrl = await SaveImage(dto.ImageBase64, ad.Id);
            ad.SetMainImage(imageUrl);
        }
        else if (!string.IsNullOrEmpty(dto.ImageUrl))
        {
            var cleanFilename = ImageNamingHelper.ExtractFileName(dto.ImageUrl);
            var currentFilename = ImageNamingHelper.ExtractFileName(ad.ImagePath);
            if (!string.IsNullOrEmpty(currentFilename) && currentFilename != cleanFilename)
            {
                _imageStorage.DeleteFile("ads", currentFilename);
            }

            if (cleanFilename != null && (cleanFilename.StartsWith("http", StringComparison.OrdinalIgnoreCase) || cleanFilename.StartsWith("hero-gradient", StringComparison.OrdinalIgnoreCase)))
            {
                ad.SetMainImage(cleanFilename);
            }
            else
            {
                var targetPrefix = $"ad_{ad.Id}_{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}";
                var finalName = ImageNamingHelper.RenameImage(cleanFilename, "ads", targetPrefix);
                ad.SetMainImage(finalName ?? cleanFilename);
            }
        }
        else
        {
            // Clear image
            var currentFilename = ImageNamingHelper.ExtractFileName(ad.ImagePath);
            if (!string.IsNullOrEmpty(currentFilename))
            {
                _imageStorage.DeleteFile("ads", currentFilename);
            }
            ad.SetMainImage(null);
        }

        ad.SetDisplayOrder(dto.DisplayOrder);
        ad.SetDisplayOptions(dto.ShowImage, dto.ShowText);

        if (dto.Images != null)
        {
            ad.AdImages.Clear();
            for (int idx = 0; idx < dto.Images.Count; idx++)
            {
                var imgItem = dto.Images[idx];
                string? savedPath = null;
                if (!string.IsNullOrEmpty(imgItem.ImageBase64))
                {
                    savedPath = await SaveImage(imgItem.ImageBase64, ad.Id, idx);
                }
                else if (!string.IsNullOrEmpty(imgItem.ImageUrl))
                {
                    savedPath = ImageNamingHelper.ExtractFileName(imgItem.ImageUrl) ?? imgItem.ImageUrl;
                }

                if (!string.IsNullOrEmpty(savedPath))
                {
                    ad.AddImage(savedPath, idx, imgItem.PriorityPoints > 0 ? imgItem.PriorityPoints : 1);
                }
            }
            if (string.IsNullOrEmpty(ad.ImagePath) && ad.AdImages.Any())
            {
                ad.SetMainImage(ad.AdImages.First().ImagePath);
            }
        }

        if (dto.IsActive)
            ad.Approve();
        else
            ad.Reject();

        await _context.SaveChangesAsync();
        return Ok(ApiResponse<bool>.Succeed(true));
    }

    [HttpDelete("{id}")]
    [Authorize(Policy = "RequireAdmin")]
    public async Task<IActionResult> DeleteAd(int id)
    {
        var ad = await _context.Ads.Include(a => a.AdImages).FirstOrDefaultAsync(a => a.Id == id);
        if (ad == null) return NotFound();

        ad.IsDeleted = true;
        ad.DeletedAt = DateTime.UtcNow;
        // _context.Ads.Remove(ad); // Use soft delete
        await _context.SaveChangesAsync();
        
        return Ok(ApiResponse<bool>.Succeed(true));
    }

    [HttpPut("reorder")]
    [Authorize(Policy = "RequireAdmin")]
    public async Task<IActionResult> ReorderAds([FromBody] List<AdOrderDto> orderList)
    {
        if (orderList == null || !orderList.Any())
            return BadRequest(ApiResponse<bool>.Fail("قائمة الترتيب فارغة"));

        var adIds = orderList.Select(o => o.Id).ToList();
        var ads = await _context.Ads.Where(a => adIds.Contains(a.Id) && !a.IsDeleted).ToListAsync();

        foreach (var item in orderList)
        {
            var ad = ads.FirstOrDefault(a => a.Id == item.Id);
            if (ad != null)
            {
                ad.SetDisplayOrder(item.DisplayOrder);
            }
        }

        await _context.SaveChangesAsync();
        return Ok(ApiResponse<bool>.Succeed(true, "تم حفظ ترتيب الإعلانات بنجاح"));
    }

    [HttpPost("{id}/track-view")]
    public async Task<IActionResult> TrackView(int id)
    {
        var ad = await _context.Ads.Include(a => a.AdImages).FirstOrDefaultAsync(a => a.Id == id);
        if (ad == null) return NotFound();
        ad.IncrementViews();
        await _context.SaveChangesAsync();
        return Ok();
    }

    [HttpPost("{id}/track-click")]
    public async Task<IActionResult> TrackClick(int id)
    {
        var ad = await _context.Ads.Include(a => a.AdImages).FirstOrDefaultAsync(a => a.Id == id);
        if (ad == null) return NotFound();
        ad.IncrementClicks();
        await _context.SaveChangesAsync();
        return Ok();
    }

    [HttpGet("my")]
    [Authorize]
    public async Task<IActionResult> GetMyAds()
    {
        var userId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (string.IsNullOrEmpty(userId)) return Unauthorized();

        var ads = await _context.Ads
            .Where(a => !a.IsDeleted && a.UserCreated == userId)
            .OrderByDescending(a => a.CreatedAt)
            .Select(a => new EnhancedAdDto
            {
                Id = a.Id,
                Title = a.Title,
                Description = a.Description,
                AdType = a.AdType,
                ImageUrl = a.ImagePath,
                TargetUrl = a.RedirectUrl,
                Placement = a.Placement,
                StartDate = a.StartDate,
                EndDate = a.EndDate,
                IsActive = a.Approved,
                ViewCount = a.Views,
                ClickCount = a.Clicks,
                AmountPaid = a.AmountPaid,
                CreatedAt = a.CreatedAt,
                ShowText = a.ShowText,
                ShowImage = a.ShowImage
            })
            .ToListAsync();

        return Ok(ApiResponse<List<EnhancedAdDto>>.Succeed(ads));
    }
}
