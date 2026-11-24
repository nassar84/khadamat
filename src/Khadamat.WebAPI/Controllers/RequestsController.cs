using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using MediatR;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Khadamat.Application.Features.Requests.Commands;
using Khadamat.Application.Features.Requests.Queries;
using Khadamat.Application.DTOs;
using Khadamat.Application.Common.Models;
using Khadamat.Infrastructure.Persistence;

namespace Khadamat.WebAPI.Controllers;

[ApiController]
[Route("v1/requests")]
[Authorize]
public class RequestsController : ControllerBase
{
    private readonly IMediator _mediator;
    private readonly KhadamatDbContext _context;

    public RequestsController(IMediator mediator, KhadamatDbContext context)
    {
        _mediator = mediator;
        _context = context;
    }

    [HttpGet("my-requests")]
    public async Task<IActionResult> GetMyRequests()
    {
        var userId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (string.IsNullOrEmpty(userId)) return Unauthorized();

        var result = await _mediator.Send(new GetUserRequestsQuery(userId));
        return Ok(result);
    }

    [HttpPost]
    public async Task<IActionResult> CreateRequest([FromBody] CreateRequestCommand command)
    {
        var userId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (string.IsNullOrEmpty(userId))
        {
            return Unauthorized(ApiResponse<int>.Fail("يجب تسجيل الدخول أولاً لطلب الخدمة"));
        }

        command.UserId = userId;
        var result = await _mediator.Send(command);
        
        if (result.Success)
            return Ok(result);
        
        return BadRequest(result);
    }

    [HttpGet("provider-requests")]
    [Authorize]
    public async Task<IActionResult> GetProviderRequests([FromQuery] int? serviceId = null)
    {
        var userId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (string.IsNullOrEmpty(userId)) return Unauthorized();

        var isAdmin = User.IsInRole("Admin") || User.IsInRole("SuperAdmin") || User.IsInRole("SystemAdmin");
        var provider = await _context.ProviderProfiles.FirstOrDefaultAsync(p => p.UserId == userId);
        if (provider == null && !isAdmin)
        {
            return Ok(new List<ServiceRequestDto>());
        }

        var result = await _mediator.Send(new GetProviderRequestsQuery(provider?.Id ?? 0, userId, isAdmin, serviceId));
        return Ok(result);
    }

    [HttpGet("admin-requests")]
    [Authorize(Roles = "Admin,SuperAdmin,SystemAdmin")]
    public async Task<IActionResult> GetAdminRequests([FromQuery] int? serviceId = null, [FromQuery] bool onlyAdminServices = false)
    {
        var userId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        var query = _context.ServiceRequests
            .Include(r => r.Service)
            .Include(r => r.Provider)
            .Include(r => r.Rating)
            .AsQueryable();

        if (serviceId.HasValue && serviceId.Value > 0)
        {
            query = query.Where(r => r.ServiceId == serviceId.Value);
        }

        if (onlyAdminServices && !string.IsNullOrEmpty(userId))
        {
            var adminProviderIds = await _context.ProviderProfiles
                .Where(p => p.UserId == userId || p.BusinessName.Contains("إدارة") || p.BusinessName.Contains("ادارة"))
                .Select(p => p.Id)
                .ToListAsync();

            query = query.Where(r => (r.Service != null && r.Service.UserCreated == userId) || adminProviderIds.Contains(r.ProviderId));
        }

        var requests = await query.OrderByDescending(r => r.CreatedAt).ToListAsync();

        var userIds = requests.Select(r => r.UserId).Where(id => !string.IsNullOrEmpty(id)).Distinct().ToList();
        var users = await _context.Users
            .Where(u => userIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id);

        var dtos = requests.Select(r => {
            users.TryGetValue(r.UserId, out var clientUser);
            var custName = !string.IsNullOrWhiteSpace(clientUser?.FullName) ? clientUser.FullName : (clientUser?.UserName ?? "عميل");
            return new ServiceRequestDto
            {
                Id = r.Id,
                UserId = r.UserId,
                CustomerName = custName,
                CustomerPhone = clientUser?.PhoneNumber ?? string.Empty,
                CustomerPhoto = clientUser?.ProfileImageUrl,
                ServiceId = r.ServiceId,
                ServiceTitle = r.Service?.Name ?? "خدمة",
                ServiceIcon = GetIconFromCategory(r.Service?.CategoryId),
                ProviderId = r.ProviderId,
                ProviderName = r.Provider?.BusinessName ?? string.Empty,
                Status = r.Status,
                StatusText = GetStatusArabic(r.Status),
                Notes = r.Notes,
                ProviderNotes = r.ProviderNotes,
                RequestedAt = r.CreatedAt,
                PreferredDate = r.PreferredDate,
                HasRated = r.Rating != null,
                RatingStars = r.Rating?.Stars,
                RatingComment = r.Rating?.Comment
            };
        }).ToList();

        return Ok(dtos);
    }

    private static string GetIconFromCategory(int? categoryId) => categoryId switch
    {
        1 => "fa-heartbeat",
        2 => "fa-wrench",
        3 => "fa-graduation-cap",
        4 => "fa-paint-roller",
        5 => "fa-car",
        _ => "fa-briefcase"
    };

    private static string GetStatusArabic(Domain.Enums.RequestStatus status) => status switch
    {
        Domain.Enums.RequestStatus.Pending => "في انتظار الموافقة",
        Domain.Enums.RequestStatus.Accepted => "تم القبول",
        Domain.Enums.RequestStatus.InProgress => "جاري التنفيذ",
        Domain.Enums.RequestStatus.Completed => "مكتمل",
        Domain.Enums.RequestStatus.Cancelled => "ملغي",
        Domain.Enums.RequestStatus.Rejected => "مرفوض",
        _ => "غير معروف"
    };

    [HttpPut("{id}/status")]
    [Authorize]
    public async Task<IActionResult> UpdateRequestStatus(int id, [FromBody] UpdateRequestStatusCommand command)
    {
        var userId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (string.IsNullOrEmpty(userId)) return Unauthorized();

        var isAdmin = User.IsInRole("Admin") || User.IsInRole("SuperAdmin") || User.IsInRole("SystemAdmin");
        var provider = await _context.ProviderProfiles.FirstOrDefaultAsync(p => p.UserId == userId);
        if (provider == null && !isAdmin)
        {
            return Forbid();
        }

        command.RequestId = id;
        command.ProviderId = provider?.Id ?? 0;
        command.IsAdmin = isAdmin;
        
        var result = await _mediator.Send(command);
        
        if (result.Success)
            return Ok(result);
        
        return BadRequest(result);
    }

    [HttpPut("my-requests/{id}/cancel")]
    [Authorize]
    public async Task<IActionResult> CancelRequest(int id)
    {
        var userId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (string.IsNullOrEmpty(userId)) return Unauthorized();

        var command = new CancelRequestCommand { RequestId = id, UserId = userId };
        
        var result = await _mediator.Send(command);
        
        if (result.Success)
            return Ok(result);
        
        return BadRequest(result);
    }
}
