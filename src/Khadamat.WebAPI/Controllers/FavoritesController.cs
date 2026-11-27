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
[Route("v1/favorites")]
public class FavoritesController : ControllerBase
{
    private readonly KhadamatDbContext _context;

    public FavoritesController(KhadamatDbContext context)
    {
        _context = context;
    }

    [HttpGet]
    [Authorize]
    public async Task<ActionResult<ApiResponse<List<ServiceDto>>>> GetMyFavorites()
    {
        var userId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value
                     ?? User.FindFirst("sub")?.Value
                     ?? User.FindFirst("nameid")?.Value;
        if (string.IsNullOrEmpty(userId)) return Unauthorized();

        try
        {
            var favorites = await _context.Favorites
                .AsNoTracking()
                .Include(f => f.Service)
                    .ThenInclude(s => s!.SubCategory)
                .Include(f => f.Service)
                    .ThenInclude(s => s!.Category)
                .Include(f => f.Service)
                    .ThenInclude(s => s!.City)
                .Include(f => f.Service)
                    .ThenInclude(s => s!.Ratings)
                .Where(f => f.UserId == userId && f.ServiceId != null && f.Service != null)
                .Select(f => f.Service!)
                .ToListAsync();

            // Convert to ServiceDto
            var dtos = favorites
                .Where(s => s != null)
                .Select(s => new ServiceDto
                {
                    Id = s.Id,
                    Title = s.Name ?? "",
                    Description = s.Description ?? "",
                    Price = s.Price,
                    Images = string.IsNullOrEmpty(s.ImageUrl) ? new List<string>() : new List<string> { s.ImageUrl },
                    SubCategoryName = s.SubCategory?.Name ?? "",
                    CategoryName = s.Category?.Name ?? "",
                    CityName = s.City?.City_Name_AR ?? "",
                    IsApproved = s.Approved,
                    Rating = s.Ratings != null && s.Ratings.Any() ? (double)s.Ratings.Average(r => r.Stars) : 0,
                    IsFavorite = true
                }).ToList();

            return Ok(ApiResponse<List<ServiceDto>>.Succeed(dtos));
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Favorites] GetMyFavorites error: {ex.Message}");
            return Ok(ApiResponse<List<ServiceDto>>.Succeed(new List<ServiceDto>()));
        }
    }

    [HttpPost("toggle/{serviceId}")]
    [Authorize]
    public async Task<IActionResult> ToggleFavorite(int serviceId)
    {
        var userId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (string.IsNullOrEmpty(userId)) return Unauthorized();

        var existing = await _context.Favorites
            .FirstOrDefaultAsync(f => f.UserId == userId && f.ServiceId == serviceId);

        bool isFavorite;
        if (existing != null)
        {
            _context.Favorites.Remove(existing);
            isFavorite = false;
        }
        else
        {
            _context.Favorites.Add(new Favorite(userId, serviceId: serviceId));
            isFavorite = true;
        }

        // Also keep Likes table in sync so likes counter and favorites counter are identical
        var existingLike = await _context.Likes
            .FirstOrDefaultAsync(l => l.UserId == userId && l.ServiceId == serviceId);
        if (isFavorite && existingLike == null)
        {
            _context.Likes.Add(new Like(userId, serviceId: serviceId));
        }
        else if (!isFavorite && existingLike != null)
        {
            _context.Likes.Remove(existingLike);
        }

        await _context.SaveChangesAsync();

        // Count total favorites for this service
        int newCount = await _context.Favorites.CountAsync(f => f.ServiceId == serviceId);

        return Ok(ApiResponse<FavoriteResultDto>.Succeed(new FavoriteResultDto
        {
            IsFavorite = isFavorite,
            FavoritesCount = newCount
        }));
    }

    [HttpGet("ids")]
    [Authorize]
    public async Task<ActionResult<ApiResponse<List<int>>>> GetMyFavoriteIds()
    {
        var userId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (string.IsNullOrEmpty(userId)) return Ok(ApiResponse<List<int>>.Succeed(new List<int>()));

        var ids = await _context.Favorites
            .Where(f => f.UserId == userId && f.ServiceId != null)
            .Select(f => f.ServiceId!.Value)
            .ToListAsync();

        return Ok(ApiResponse<List<int>>.Succeed(ids));
    }
}

public class FavoriteResultDto
{
    public bool IsFavorite { get; set; }
    public int FavoritesCount { get; set; }
}

