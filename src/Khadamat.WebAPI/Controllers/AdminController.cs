using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Khadamat.Application.Common.Models;
using Khadamat.Application.DTOs;
using Khadamat.Infrastructure.Identity;
using Khadamat.Infrastructure.Persistence;
using Khadamat.Domain.Entities;
using Khadamat.Domain.Enums;
using Khadamat.Domain.Common;
using Khadamat.Application.Features.Services.Commands;
using Khadamat.Application.Features.Services.Queries;
using Khadamat.Infrastructure.Services;
using System.IO;

using Khadamat.Application.Interfaces;

namespace Khadamat.WebAPI.Controllers;

[ApiController]
[Route("v1/admin")]
[Authorize(Policy = "RequireAdmin")]
public class AdminController : ControllerBase
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly KhadamatDbContext _context;
    private readonly MediatR.IMediator _mediator;
    private readonly INotificationService _notificationService;

    private readonly Khadamat.Application.Interfaces.IImageStorageService _imageStorage;
    private readonly IServiceScopeFactory _scopeFactory;

    public AdminController(
        UserManager<ApplicationUser> userManager, 
        KhadamatDbContext context, 
        MediatR.IMediator mediator,
        INotificationService notificationService,
        Khadamat.Application.Interfaces.IImageStorageService imageStorage,
        IServiceScopeFactory scopeFactory)
    {
        _userManager = userManager;
        _context = context;
        _mediator = mediator;
        _notificationService = notificationService;
        _imageStorage = imageStorage;
        _scopeFactory = scopeFactory;
    }

    [HttpGet("users")]
    public async Task<ActionResult<ApiResponse<List<UserDto>>>> GetAllUsers()
    {
        var currentUser = await _userManager.GetUserAsync(User);
        var currentUserRoles = currentUser != null ? await _userManager.GetRolesAsync(currentUser) : new List<string>();
        var currentUserRole = currentUserRoles.FirstOrDefault() ?? "Guest";
        var isSuperAdmin = currentUserRole == "SuperAdmin";

        Console.WriteLine($"[GetAllUsers] Current User: {currentUser?.Email}, Role: {currentUserRole}, IsSuperAdmin: {isSuperAdmin}");

        // Filter out deleted users explicitly (UserManager.Users doesn't respect global query filters)
        // Default ordering: newest users first
        var users = await _userManager.Users.Where(u => !u.IsDeleted).OrderByDescending(u => u.CreatedAt).ToListAsync();
        Console.WriteLine($"[GetAllUsers] Total active users in DB: {users.Count}");

        var baseUrl = GetBaseUrl();
        var allServices = await _context.Services
            .Where(s => !s.IsDeleted)
            .Select(s => new
            {
                s.Id,
                s.Name,
                ProviderUserId = s.ProviderProfile != null ? s.ProviderProfile.UserId : null,
                UserCreated = s.UserCreated,
                Phone1 = s.Phone1,
                WhatsApp = s.WhatsApp
            })
            .ToListAsync();

        var userDtos = new List<UserDto>();

        foreach (var user in users)
        {
            var roles = await _userManager.GetRolesAsync(user);
            var role = roles.FirstOrDefault() ?? "User";

            // LOG ALL USERS BEFORE FILTERING (DEBUG)
            Console.WriteLine($"[GetAllUsers] Processing ID: {user.Id}, Email: {user.Email}, Role in AspNetRoles: {role}, Role in User Property: {user.Role}");

            // Logic:
            // 1. SuperAdmin sees EVERYONE.
            // 2. SystemAdmin sees "User", "Provider", and THEMSELVES.
            // 3. SystemAdmin should NOT see other "SystemAdmin" or "SuperAdmin".
            
            bool canSee = isSuperAdmin; // SuperAdmin sees all
            
            if (!canSee)
            {
                // If not super admin, we check if it's the user himself
                if (user.Id == currentUser?.Id)
                {
                    canSee = true;
                }
                // Or if the target user is a regular User or a Provider
                else if (role == "User" || role == "Provider" || user.Role == UserRole.User)
                {
                    canSee = true;
                }
            }

            if (!canSee)
            {
                Console.WriteLine($"[GetAllUsers] Skipping {user.Email} (Role: {role}) - Access Denied for current requester role: {currentUserRole}");
                continue;
            }

            var normPhone = !string.IsNullOrWhiteSpace(user.PhoneNumber) ? PhoneNumberHelper.NormalizeDigits(user.PhoneNumber) : null;
            var matchedService = allServices.FirstOrDefault(s =>
                (!string.IsNullOrEmpty(s.ProviderUserId) && s.ProviderUserId == user.Id) ||
                (!string.IsNullOrEmpty(s.UserCreated) && s.UserCreated == user.Id)
            ) ?? (normPhone != null ? allServices.FirstOrDefault(s =>
                (!string.IsNullOrWhiteSpace(s.Phone1) && PhoneNumberHelper.NormalizeDigits(s.Phone1) == normPhone) ||
                (!string.IsNullOrWhiteSpace(s.WhatsApp) && PhoneNumberHelper.NormalizeDigits(s.WhatsApp) == normPhone)
            ) : null);

            userDtos.Add(new UserDto
            {
                Id = user.Id,
                UserName = user.UserName ?? "",
                FullName = user.FullName,
                Email = user.Email ?? "",
                PhoneNumber = user.PhoneNumber,
                CityId = user.CityId,
                Role = role,
                IsActive = user.IsActive,
                IsProvider = user.IsProvider,
                IsVerified = user.IsVerified,
                ProfileImageUrl = user.ProfileImageUrl,
                Gender = user.Gender,
                CreatedAt = user.CreatedAt,
                Bio = user.Bio,
                WebsiteUrl = user.WebsiteUrl,
                InstagramUrl = user.InstagramUrl,
                TwitterUrl = user.TwitterUrl,
                FacebookUrl = user.FacebookUrl,
                LinkedInUrl = user.LinkedInUrl,
                TikTokUrl = user.TikTokUrl,
                ServiceId = matchedService?.Id,
                ServiceName = matchedService?.Name,
                ServiceUrl = matchedService != null ? $"{baseUrl}/service/{matchedService.Id}" : null,
                DefaultPassword = "Khadamat123"
            });
        }

        userDtos = userDtos.OrderByDescending(u => u.CreatedAt).ToList();
        Console.WriteLine($"[GetAllUsers] Final count of users allowed for {currentUser?.Email} (Role: {currentUserRole}): {userDtos.Count}");
        return Ok(ApiResponse<List<UserDto>>.Succeed(userDtos));
    }

    [HttpPost("users")]
    public async Task<IActionResult> CreateUser([FromBody] CreateUserDto dto)
    {
        // Validate input
        if (string.IsNullOrWhiteSpace(dto.Email) || string.IsNullOrWhiteSpace(dto.Password))
        {
            return BadRequest(ApiResponse<bool>.Fail("البريد الإلكتروني وكلمة المرور مطلوبان"));
        }

        // Check if user already exists
        var existingUser = await _userManager.FindByEmailAsync(dto.Email);
        if (existingUser != null)
        {
            return BadRequest(ApiResponse<bool>.Fail("البريد الإلكتروني مستخدم بالفعل"));
        }

        // Check if username already exists
        var normalizedPhone = !string.IsNullOrWhiteSpace(dto.PhoneNumber) ? PhoneNumberHelper.NormalizeDigits(dto.PhoneNumber.Trim()) : null;
        var finalUserName = !string.IsNullOrWhiteSpace(dto.UserName) 
            ? PhoneNumberHelper.ToEnglishDigits(dto.UserName.Trim()) 
            : (!string.IsNullOrWhiteSpace(normalizedPhone) ? normalizedPhone : dto.Email.Trim());

        var existingUserByName = await _userManager.FindByNameAsync(finalUserName);
        if (existingUserByName != null)
        {
            return BadRequest(ApiResponse<bool>.Fail("اسم المستخدم مستخدم بالفعل، يرجى اختيار اسم آخر"));
        }

        if (!User.IsInRole("SuperAdmin") && (dto.Role == "SuperAdmin" || dto.Role == "SystemAdmin"))
        {
            return Forbid("لا يمكنك إنشاء مستخدمين بصلاحيات إدارية.");
        }

        var isProvider = string.Equals(dto.Role, "Provider", StringComparison.OrdinalIgnoreCase);
        var finalPassword = !string.IsNullOrWhiteSpace(dto.Password) ? dto.Password : "Khadamat123";

        // Create new user
        var newUser = new ApplicationUser
        {
            UserName = finalUserName,
            Email = dto.Email.Trim(),
            FullName = dto.FullName?.Trim() ?? string.Empty,
            PhoneNumber = normalizedPhone ?? dto.PhoneNumber?.Trim(),
            CityId = dto.CityId,
            IsProvider = isProvider,
            ProfileImageUrl = dto.ProfileImageUrl,
            IsActive = true,
            IsVerified = true,
            CreatedAt = DateTime.UtcNow
        };

        var result = await _userManager.CreateAsync(newUser, finalPassword);
        if (!result.Succeeded)
        {
            return BadRequest(ApiResponse<bool>.Fail(string.Join(", ", result.Errors.Select(e => e.Description))));
        }

        // Assign role
        var roleToAssign = string.IsNullOrWhiteSpace(dto.Role) ? "User" : dto.Role;
        await _userManager.AddToRoleAsync(newUser, roleToAssign);

        var baseUrl = GetBaseUrl();
        var userNormPhone = !string.IsNullOrWhiteSpace(newUser.PhoneNumber) ? PhoneNumberHelper.NormalizeDigits(newUser.PhoneNumber) : null;
        var matchedService = await _context.Services
            .Where(s => !s.IsDeleted)
            .Where(s => userNormPhone != null && (s.Phone1 == userNormPhone || s.WhatsApp == userNormPhone))
            .Select(s => new { s.Id, s.Name })
            .FirstOrDefaultAsync();

        return Ok(ApiResponse<UserDto>.Succeed(new UserDto
        {
            Id = newUser.Id,
            FullName = newUser.FullName,
            UserName = newUser.UserName,
            Email = newUser.Email ?? "",
            PhoneNumber = newUser.PhoneNumber,
            Role = roleToAssign,
            IsProvider = isProvider,
            IsActive = newUser.IsActive,
            IsVerified = newUser.IsVerified,
            ProfileImageUrl = newUser.ProfileImageUrl,
            CreatedAt = newUser.CreatedAt,
            DefaultPassword = finalPassword,
            ServiceId = matchedService?.Id,
            ServiceName = matchedService?.Name,
            ServiceUrl = matchedService != null ? $"{baseUrl}/service/{matchedService.Id}" : null
        }));
    }

    [HttpPut("users/{id}")]
    public async Task<IActionResult> UpdateUser(string id, [FromBody] UserDto dto)
    {
        var user = await _userManager.FindByIdAsync(id);
        if (user == null) return NotFound(ApiResponse<bool>.Fail("المستخدم غير موجود"));

        var currentUser = await _userManager.GetUserAsync(User);
        var targetRoles = await _userManager.GetRolesAsync(user);
        
        // Security Check: 
        // 1. Only SuperAdmin can edit other Admins (SystemAdmin or SuperAdmin).
        // 2. SystemAdmin can edit themselves.
        // 3. SystemAdmin can edit regular Users and Providers.
        if (!User.IsInRole("SuperAdmin") && (targetRoles.Contains("SuperAdmin") || targetRoles.Contains("SystemAdmin")))
        {
            if (user.Id != currentUser?.Id)
            {
                return Forbid("لا يمكنك تعديل بيانات هذا المستخدم.");
            }
        }

        user.FullName = dto.FullName;
        
        // Handle Email & UserName sync
        var emailChanged = !string.Equals(user.Email, dto.Email, StringComparison.OrdinalIgnoreCase);
        if (emailChanged && !string.IsNullOrWhiteSpace(dto.Email))
        {
            // Check if new email is taken
            var emailUser = await _userManager.FindByEmailAsync(dto.Email);
            if (emailUser != null && emailUser.Id != id)
            {
                return BadRequest(ApiResponse<bool>.Fail("البريد الإلكتروني مستخدم بالفعل لمستخدم آخر"));
            }
            
            user.Email = dto.Email;
            user.NormalizedEmail = dto.Email.ToUpper();
            
            // If UserName was previously matching Email, keep them in sync
            if (string.Equals(user.UserName, user.Email, StringComparison.OrdinalIgnoreCase) || 
                string.IsNullOrEmpty(user.UserName))
            {
                user.UserName = dto.Email;
                user.NormalizedUserName = dto.Email.ToUpper();
            }
        }

        if (!string.IsNullOrEmpty(dto.UserName) && 
            !string.Equals(user.UserName, dto.UserName, StringComparison.OrdinalIgnoreCase))
        {
            var nameUser = await _userManager.FindByNameAsync(dto.UserName);
            if (nameUser != null && nameUser.Id != id)
            {
                return BadRequest(ApiResponse<bool>.Fail("اسم المستخدم مستخدم بالفعل"));
            }
            user.UserName = dto.UserName;
            user.NormalizedUserName = dto.UserName.ToUpper();
        }

        user.PhoneNumber = string.IsNullOrWhiteSpace(dto.PhoneNumber) ? null : dto.PhoneNumber;
        user.CityId = dto.CityId;
        user.IsActive = dto.IsActive;
        user.IsVerified = dto.IsVerified;

        var cleanImage = ImageNamingHelper.ExtractFileName(dto.ProfileImageUrl);
        if (!string.IsNullOrEmpty(cleanImage) && cleanImage != user.ProfileImageUrl)
        {
            // Delete old file
            if (!string.IsNullOrEmpty(user.ProfileImageUrl) && !user.ProfileImageUrl.StartsWith("http"))
            {
                _imageStorage.DeleteFile("users", user.ProfileImageUrl);
            }
            user.ProfileImageUrl = ImageNamingHelper.RenameImage(cleanImage, "users", $"u_{user.Id}");
        }
        else if (string.IsNullOrEmpty(cleanImage))
        {
            if (!string.IsNullOrEmpty(user.ProfileImageUrl) && !user.ProfileImageUrl.StartsWith("http"))
            {
                _imageStorage.DeleteFile("users", user.ProfileImageUrl);
            }
            user.ProfileImageUrl = null;
        }
        else
        {
            user.ProfileImageUrl = cleanImage;
        }

        user.Gender = dto.Gender;
        user.Bio = dto.Bio;
        user.WebsiteUrl = dto.WebsiteUrl;
        user.InstagramUrl = dto.InstagramUrl;
        user.TwitterUrl = dto.TwitterUrl;
        user.FacebookUrl = dto.FacebookUrl;
        user.LinkedInUrl = dto.LinkedInUrl;
        user.TikTokUrl = dto.TikTokUrl;

        // Role Update Support (convenience for the Admin Dashboard)
        if (!string.IsNullOrEmpty(dto.Role))
        {
            var currentRole = (await _userManager.GetRolesAsync(user)).FirstOrDefault();
            if (currentRole != dto.Role)
            {
                // Restriction: SystemAdmin cannot promote to Admin roles
                if (!User.IsInRole("SuperAdmin") && (dto.Role == "SuperAdmin" || dto.Role == "SystemAdmin"))
                {
                    // Ignore role change if not allowed, or return error? 
                    // Let's just ignore it or keep the old one for non-SuperAdmins.
                }
                else 
                {
                    var userRoles = await _userManager.GetRolesAsync(user);
                    if (userRoles.Any()) await _userManager.RemoveFromRolesAsync(user, userRoles);
                    await _userManager.AddToRoleAsync(user, dto.Role);
                    
                    // Update the user.Role enum too
                    if (Enum.TryParse<UserRole>(dto.Role, out var roleEnum))
                    {
                        user.Role = roleEnum;
                    }
                }
            }
        }

        var result = await _userManager.UpdateAsync(user);
        if (!result.Succeeded) 
            return BadRequest(ApiResponse<bool>.Fail(string.Join(", ", result.Errors.Select(e => e.Description))));

        return Ok(ApiResponse<bool>.Succeed(true));
    }

    [HttpPost("users/{id}/role")]
    public async Task<IActionResult> UpdateUserRole(string id, [FromBody] string role)
    {
        var user = await _userManager.FindByIdAsync(id);
        if (user == null) return NotFound();

        var targetRoles = await _userManager.GetRolesAsync(user);
        if (!User.IsInRole("SuperAdmin") && (targetRoles.Contains("SuperAdmin") || targetRoles.Contains("SystemAdmin")))
        {
            return Forbid("لا يمكنك تعديل أدوار هذا المستخدم.");
        }

        if (role == "SuperAdmin" || role == "SystemAdmin")
        {
            if (!User.IsInRole("SuperAdmin"))
            {
                return Forbid("لا يمكنك تعيين أدوار إدارية.");
            }
        }

        var currentRoles = await _userManager.GetRolesAsync(user);
        
        // Remove old roles
        await _userManager.RemoveFromRolesAsync(user, currentRoles);
        
        // Add new role
        var result = await _userManager.AddToRoleAsync(user, role);
        if (!result.Succeeded) return BadRequest(result.Errors);

        return Ok(ApiResponse<bool>.Succeed(true));
    }

    [HttpPost("users/change-password")]
    public async Task<IActionResult> ChangeUserPassword([FromBody] ChangePasswordDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.UserId) || string.IsNullOrWhiteSpace(dto.NewPassword))
        {
            return BadRequest(ApiResponse<bool>.Fail("بيانات غير مكتملة"));
        }

        var user = await _userManager.FindByIdAsync(dto.UserId);
        if (user == null) return NotFound();

        var targetRoles = await _userManager.GetRolesAsync(user);
        if (!User.IsInRole("SuperAdmin") && (targetRoles.Contains("SuperAdmin") || targetRoles.Contains("SystemAdmin")))
        {
            return Forbid("لا يمكنك تغيير كلمة مرور هذا المستخدم.");
        }

        // Use Remove/Add password to force update without needing current password
        var removeResult = await _userManager.RemovePasswordAsync(user);
        // If user didn't have a password (e.g. external login), it's fine.
        
        var addResult = await _userManager.AddPasswordAsync(user, dto.NewPassword);
        if (!addResult.Succeeded)
        {
            return BadRequest(ApiResponse<bool>.Fail(string.Join(", ", addResult.Errors.Select(e => e.Description))));
        }

        return Ok(ApiResponse<bool>.Succeed(true));
    }

    [HttpGet("stats")]
    public async Task<ActionResult<ApiResponse<AdminStatsDto>>> GetStats()
    {
        var stats = new AdminStatsDto
        {
            TotalUsers = await _userManager.Users.CountAsync(),
            TotalProviders = await _context.ProviderProfiles.CountAsync(),
            TotalServices = await _context.Services.CountAsync(),
            TotalOrders = 0 // Placeholder until orders are implemented
        };

        return Ok(ApiResponse<AdminStatsDto>.Succeed(stats));
    }

    [HttpGet("providers/pending")]
    public async Task<ActionResult<ApiResponse<List<PendingProviderDto>>>> GetPendingProviders()
    {
        var pendingProviders = await _context.ProviderProfiles
            .Where(p => !p.Verified)
            .Include(p => p.City)
            .ToListAsync();

        var result = new List<PendingProviderDto>();

        foreach (var p in pendingProviders)
        {
            var user = await _userManager.FindByIdAsync(p.UserId);
            if (user != null)
            {
                result.Add(new PendingProviderDto
                {
                    Id = p.Id,
                    UserId = p.UserId,
                    Name = user.FullName,
                    Email = user.Email ?? "",
                    BusinessName = p.BusinessName,
                    Phone = p.ContactNumber,
                    City = p.City?.City_Name_AR ?? "",
                    Expertise = p.Bio,
                    JoinedAt = p.CreatedAt,
                    IdCardImage = p.IdCardImage ?? "",
                    CertificateImage = p.CertificateImage ?? ""
                });
            }
        }

        return Ok(ApiResponse<List<PendingProviderDto>>.Succeed(result));
    }

    [HttpPost("providers/{id}/approve")]
    public async Task<IActionResult> ApproveProvider(int id)
    {
        var provider = await _context.ProviderProfiles.FindAsync(id);
        if (provider == null) return NotFound();

        provider.Verified = true;
        
        var user = await _userManager.FindByIdAsync(provider.UserId);
        if (user != null)
        {
            user.IsProvider = true;
            user.IsVerified = true;
            await _userManager.UpdateAsync(user);
        }

        await _context.SaveChangesAsync();

        // Notify Provider (DB + Real-time SignalR)
        try
        {
            await _notificationService.SendNotificationAsync(
                provider.UserId,
                "تم قبول حسابك كمقدم خدمة 🎉",
                "تهانينا! تمت مراجعة حسابك وتفعيله بنجاح، يمكنك الآن إدارة خدماتك واستقبال الطلبات.",
                "ProviderApproved",
                "/provider/dashboard"
            );
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[AdminController] Error sending provider approval notification: {ex.Message}");
        }

        return Ok(ApiResponse<bool>.Succeed(true));
    }

    [HttpPost("providers/{id}/reject")]
    public async Task<IActionResult> RejectProvider(int id)
    {
        var provider = await _context.ProviderProfiles.FindAsync(id);
        if (provider == null) return NotFound();

        var userId = provider.UserId;

        // Notify Provider (DB + Real-time SignalR) - before removing the profile
        try
        {
            await _notificationService.SendNotificationAsync(
                userId,
                "تحديث بشأن طلب الانضمام كمقدم خدمة",
                "نأسف لإبلاغك بأنه لم يتم قبول طلب الانضمام في الوقت الحالي، يمكنك مراجعة بياناتك والتواصل مع الإدارة.",
                "ProviderRejected",
                "/profile"
            );
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[AdminController] Error sending provider rejection notification: {ex.Message}");
        }

        _context.ProviderProfiles.Remove(provider);
        await _context.SaveChangesAsync();
        
        return Ok(ApiResponse<bool>.Succeed(true));
    }

    [HttpPost("users/{id}/toggle-status")]
    public async Task<IActionResult> ToggleUserStatus(string id)
    {
        var user = await _userManager.FindByIdAsync(id);
        if (user == null) return NotFound();


        var targetRoles = await _userManager.GetRolesAsync(user);
        if (!User.IsInRole("SuperAdmin") && (targetRoles.Contains("SuperAdmin") || targetRoles.Contains("SystemAdmin")))
        {
            return Forbid("لا يمكنك تغيير حالة هذا المستخدم.");
        }

        // Prevent toggling own status
        var currentUserId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (id == currentUserId)
        {
            return BadRequest(ApiResponse<bool>.Fail("لا يمكنك تعطيل حسابك الشخصي."));
        }

        user.IsActive = !user.IsActive;
        await _userManager.UpdateAsync(user);
        return Ok(ApiResponse<bool>.Succeed(user.IsActive));
    }

    [HttpDelete("users/{id}")]
    public async Task<IActionResult> DeleteUser(string id)
    {
        var user = await _userManager.FindByIdAsync(id);
        if (user == null) return NotFound(ApiResponse<bool>.Fail("المستخدم غير موجود"));

        var targetRoles = await _userManager.GetRolesAsync(user);
        if (!User.IsInRole("SuperAdmin") && (targetRoles.Contains("SuperAdmin") || targetRoles.Contains("SystemAdmin")))
        {
            return Forbid("لا يمكنك حذف هذا المستخدم.");
        }

        // Prevent deleting own account
        var currentUserId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (id == currentUserId)
        {
            return BadRequest(ApiResponse<bool>.Fail("لا يمكنك حذف حسابك الشخصي."));
        }

        // Soft Delete
        user.IsDeleted = true;
        user.DeletedAt = DateTime.UtcNow;
        user.DeletedBy = currentUserId;
        user.IsActive = false; // Also de-activate

        var result = await _userManager.UpdateAsync(user);
        if (!result.Succeeded) 
            return BadRequest(ApiResponse<bool>.Fail(string.Join(", ", result.Errors.Select(e => e.Description))));
        
        return Ok(ApiResponse<bool>.Succeed(true));
    }

    [HttpPost("services/{id}/approve")]
    public async Task<IActionResult> ApproveService(int id)
    {
        var service = await _context.Services.FindAsync(id);
        if (service == null) return NotFound();

        service.Approve();

        // Ensure user is marked as provider, but do not auto-verify official documents (handled strictly via ApproveProvider)
        var provider = await _context.ProviderProfiles.FindAsync(service.ProviderProfileId);
        if (provider == null && !string.IsNullOrEmpty(service.UserCreated))
        {
            provider = await _context.ProviderProfiles.FirstOrDefaultAsync(p => p.UserId == service.UserCreated);
        }

        var providerUserId = provider?.UserId ?? service.UserCreated;
        if (!string.IsNullOrEmpty(providerUserId))
        {
            var user = await _userManager.FindByIdAsync(providerUserId);
            if (user != null && !user.IsProvider)
            {
                user.IsProvider = true;
                await _userManager.UpdateAsync(user);
            }
        }

        await _context.SaveChangesAsync();

        // Notify Service Owner (DB + Real-time SignalR + FCM Push)
        try
        {
            var ownerUserId = service.UserCreated ?? provider?.UserId;
            if (!string.IsNullOrEmpty(ownerUserId))
            {
                await _notificationService.SendNotificationAsync(
                    ownerUserId,
                    "تمت الموافقة على خدمتك ونشرها بنجاح 🎉",
                    $"تهانينا! تمت مراجعة واعتماد خدمتك «{service.Name}» على منصة خدماوي. يمكنك الآن مشاركة كارت التسويق ورسالتك الترويجية لجذب المزيد من الزبائن.",
                    "ServiceApproved",
                    $"/service/{service.Id}",
                    service.ImageUrl
                );
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[AdminController] Error sending service approval notification: {ex.Message}");
        }

        // Broadcast notification to users announcing the new service (DB + SignalR + FCM Push)
        try
        {
            var serviceRoute = $"/service/{service.Id}";
            var broadcastTitle = $"خدمة جديدة: {service.Name} ✨";
            var broadcastDesc = !string.IsNullOrWhiteSpace(service.Description)
                ? (service.Description.Length > 120 ? service.Description.Substring(0, 120) + "..." : service.Description)
                : $"تمت إضافة خدمة جديدة «{service.Name}» على منصة خدماوى، تصفح تفاصيل الخدمة وتواصل مع مقدم الخدمة الآن!";

            await _notificationService.SendBroadcastAsync(
                broadcastTitle,
                broadcastDesc,
                "NewServiceAnnouncement",
                serviceRoute,
                role: null,           // all users
                governorateId: null,  // all governorates
                cityId: service.CityId, // users in same city or area
                mainCategoryId: null,  // all categories
                imageUrl: service.ImageUrl
            );
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[AdminController] Error broadcasting new service announcement: {ex.Message}");
        }

        // Auto-post welcome announcement with card image to Facebook Page in background
        _ = Task.Run(async () =>
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var fbService = scope.ServiceProvider.GetRequiredService<Khadamat.Application.Interfaces.IFacebookPostService>();
                await fbService.PostServiceWelcomeAsync(service.Id);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[AdminController] Facebook auto-post on approval error: {ex.Message}");
            }
        });

        return Ok(ApiResponse<bool>.Succeed(true));
    }

    [HttpPost("services/{id}/post-to-facebook")]
    public async Task<IActionResult> PostServiceToFacebook(int id)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var fbService = scope.ServiceProvider.GetRequiredService<Khadamat.Application.Interfaces.IFacebookPostService>();
            var result = await fbService.PostServiceWelcomeAsync(id);
            if (result.Success)
            {
                return Ok(ApiResponse<string>.Succeed(result.PostId ?? "success", "تم نشر كارت وترحيب الخدمة على صفحة فيسبوك بنجاح!"));
            }
            return BadRequest(ApiResponse<string>.Fail(result.ErrorMessage ?? "فشل النشر على صفحة فيسبوك"));
        }
        catch (Exception ex)
        {
            return StatusCode(500, ApiResponse<string>.Fail($"خطأ أثناء النشر على فيسبوك: {ex.Message}"));
        }
    }

    [HttpPost("facebook/test-post")]
    public async Task<IActionResult> TestFacebookPost([FromBody] TestFacebookPostRequest? request)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var fbService = scope.ServiceProvider.GetRequiredService<Khadamat.Application.Interfaces.IFacebookPostService>();
            var result = await fbService.TestPostAsync(request?.Message ?? string.Empty);
            if (result.Success)
            {
                return Ok(ApiResponse<string>.Succeed(result.PostId ?? "success", "تم نشر المنشور التجريبي على صفحة فيسبوك بنجاح!"));
            }
            return BadRequest(ApiResponse<string>.Fail(result.ErrorMessage ?? "فشل اختبار النشر على صفحة فيسبوك"));
        }
        catch (Exception ex)
        {
            return StatusCode(500, ApiResponse<string>.Fail($"خطأ أثناء اختبار النشر على فيسبوك: {ex.Message}"));
        }
    }

    [HttpPost("services/{id}/reject")]
    public async Task<IActionResult> RejectService(int id)
    {
        var service = await _context.Services.FindAsync(id);
        if (service == null) return NotFound();

        // Notify Service Owner before soft delete (DB + Real-time SignalR)
        try
        {
            var ownerUserId = service.UserCreated;
            if (string.IsNullOrEmpty(ownerUserId))
            {
                var p = await _context.ProviderProfiles.FindAsync(service.ProviderProfileId);
                ownerUserId = p?.UserId;
            }
            if (!string.IsNullOrEmpty(ownerUserId))
            {
                await _notificationService.SendNotificationAsync(
                    ownerUserId,
                    "تحديث بشأن خدمتك",
                    $"تم رفض نشر خدمتك \"{service.Name}\" من قبل الإدارة، يمكنك مراجعة البيانات والتواصل مع الإدارة.",
                    "ServiceRejected",
                    "/provider/my-services"
                );
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[AdminController] Error sending service rejection notification: {ex.Message}");
        }

        // Soft Delete
        service.Reject("تم الرفض أو الحذف بواسطة المدير");
        // We set IsDeleted for soft delete as configured in DbContext
        var currentUserId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        
        // Use reflection or just access property if base type is known. 
        // Service inherits from BaseEntity which has IsDeleted.
        service.IsDeleted = true;
        service.DeletedAt = DateTime.UtcNow;
        service.DeletedBy = currentUserId;

        await _context.SaveChangesAsync();
        return Ok(ApiResponse<bool>.Succeed(true));
    }

    [HttpPost("services/{id}/toggle-status")]
    public async Task<IActionResult> ToggleServiceStatus(int id)
    {
        var service = await _context.Services.FindAsync(id);
        if (service == null) return NotFound(ApiResponse<bool>.Fail("الخدمة غير موجودة"));

        if (service.Approved)
        {
            service.Reject("تم إيقاف الخدمة مؤقتاً بواسطة الإدارة");
        }
        else
        {
            service.Approve();
        }
        service.IsDeleted = false;
        await _context.SaveChangesAsync();

        var msg = service.Approved ? "تم تفعيل واعتماد الخدمة بنجاح" : "تم إيقاف الخدمة مؤقتاً بنجاح";
        return Ok(ApiResponse<bool>.Succeed(service.Approved, msg));
    }

    [HttpPost("services/{id}/change-owner")]
    public async Task<IActionResult> ChangeServiceOwner(int id, [FromBody] string newUserId)
    {
        var service = await _context.Services.FindAsync(id);
        if (service == null) return NotFound(ApiResponse<bool>.Fail("الخدمة غير موجودة"));

        var user = await _userManager.FindByIdAsync(newUserId);
        if (user == null) return NotFound(ApiResponse<bool>.Fail("المستخدم غير موجود"));

        // التحقق من استيفاء شروط مزود الخدمة (أرقام تواصل وموقع مسجل)
        if (string.IsNullOrWhiteSpace(user.PhoneNumber))
        {
            return BadRequest(ApiResponse<bool>.Fail("المستخدم لا يملك رقم هاتف مسجل. يرجى استكمال بيانات التواصل أولاً."));
        }

        if (!user.CityId.HasValue || user.CityId.Value <= 0)
        {
            return BadRequest(ApiResponse<bool>.Fail("المستخدم ليس لديه محافظة أو مدينة مسجلة. يرجى استكمال بيانات الموقع أولاً."));
        }

        // Find or create provider profile for the new user
        var providerProfile = await _context.ProviderProfiles.FirstOrDefaultAsync(p => p.UserId == newUserId);
        if (providerProfile == null)
        {
            providerProfile = new ProviderProfile
            {
                UserId = newUserId,
                BusinessName = !string.IsNullOrWhiteSpace(user.FullName) ? user.FullName : "بدون اسم",
                ContactNumber = user.PhoneNumber ?? "",
                CityId = user.CityId,
                Verified = true
            };
            providerProfile.CreatedAt = DateTime.UtcNow;
            _context.ProviderProfiles.Add(providerProfile);
            await _context.SaveChangesAsync(); // save to get ID
        }
        else
        {
            if (string.IsNullOrWhiteSpace(providerProfile.ContactNumber))
            {
                providerProfile.ContactNumber = user.PhoneNumber ?? "";
            }
            if (!providerProfile.CityId.HasValue && user.CityId.HasValue)
            {
                providerProfile.CityId = user.CityId;
            }
        }

        // Ensure provider has an active subscription
        if (providerProfile.SubscriptionId == null)
        {
            try
            {
                var freePlan = await _context.SubscriptionPlans.FirstOrDefaultAsync(p => p.Price == 0)
                               ?? await _context.SubscriptionPlans.FirstOrDefaultAsync();
                if (freePlan != null)
                {
                    int duration = freePlan.DurationInDays > 0 ? freePlan.DurationInDays : 90;
                    var newSub = new ProviderSubscription(providerProfile.Id, freePlan.Id, duration);
                    _context.ProviderSubscriptions.Add(newSub);
                    await _context.SaveChangesAsync();
                    providerProfile.SubscriptionId = newSub.Id;
                }
            }
            catch (Exception ex)
            {
                Serilog.Log.Warning(ex, "Could not auto-assign free subscription during ChangeServiceOwner");
            }
        }

        if (!user.IsProvider)
        {
            user.IsProvider = true;
            await _userManager.UpdateAsync(user);
        }

        var roles = await _userManager.GetRolesAsync(user);
        if (!roles.Contains("Provider"))
        {
            await _userManager.AddToRoleAsync(user, "Provider");
        }

        service.ReassignOwner(providerProfile.Id, newUserId);

        await _context.SaveChangesAsync();

        var baseUrl = GetBaseUrl();
        var serviceUrl = $"{baseUrl}/service/{service.Id}";
        var phoneForMsg = user.PhoneNumber ?? user.UserName ?? "";
        var defaultPassword = "Khadamat123";

        var welcomeMessage =
            $"مرحباً بك في منصة وتطبيق خدماوي! 🌸\n" +
            $"تم ربط وتعيين خدمتك «{service.Name}» بحسابك بنجاح 🌟\n\n" +
            $"بيانات تسجيل الدخول لحسابك كمزود خدمة:\n" +
            $"👤 اسم المستخدم (رقم الهاتف): {phoneForMsg}\n" +
            $"🔑 كلمة المرور الافتراضية: {defaultPassword}\n\n" +
            $"🔗 رابط صفحة خدمتك المباشر:\n{serviceUrl}\n\n" +
            $"📲 يمكنك الآن تسجيل الدخول وإدارة خدمتك واستقبال طلبات العملاء.\n" +
            $"نتمنى لك كل التوفيق والنجاح! ✨";

        var whatsAppUrl = !string.IsNullOrWhiteSpace(phoneForMsg)
            ? PhoneNumberHelper.GetWhatsAppUrl(phoneForMsg, welcomeMessage)
            : null;

        // إرسال تنبيه وإشعار داخلي + FCM للمستخدم
        try
        {
            await _notificationService.SendNotificationAsync(
                newUserId,
                "تم ربط خدمة جديدة بحسابك 🌟",
                $"تم تعيينك كمزود مسؤول عن خدمة: «{service.Name}».\nاسم المستخدم: {phoneForMsg}\nكلمة المرور: {defaultPassword}\nرابط الخدمة: {serviceUrl}",
                "ServiceAssigned",
                $"/service/{service.Id}"
            );
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[AdminController] Error sending service assignment notification: {ex.Message}");
        }

        var resultDto = new ServiceAssignmentResultDto
        {
            ServiceId = service.Id,
            ServiceTitle = service.Name,
            IsNewUser = false,
            UserId = newUserId,
            UserName = phoneForMsg,
            PhoneNumber = phoneForMsg,
            DefaultPassword = defaultPassword,
            ServiceUrl = serviceUrl,
            WhatsAppUrl = whatsAppUrl,
            MessageText = welcomeMessage
        };

        return Ok(ApiResponse<ServiceAssignmentResultDto>.Succeed(resultDto, $"تم ربط الخدمة بالمستخدم '{user.FullName}' بنجاح وإرسال الإشعار"));
    }

    private string GetBaseUrl()
    {
        var scheme = Request.Headers["X-Forwarded-Proto"].FirstOrDefault() ?? Request.Scheme;
        var host = Request.Headers["X-Forwarded-Host"].FirstOrDefault() ?? Request.Host.ToString();
        string baseUrl = $"{scheme}://{host}".TrimEnd('/');

        if (baseUrl.Contains("localhost") || baseUrl.Contains("127.0.0.1") || baseUrl.Contains("::1"))
        {
            var config = HttpContext.RequestServices.GetService<Microsoft.Extensions.Configuration.IConfiguration>();
            var configUrl = config?["ApiSettings:WebAppBaseUrl"];
            if (!string.IsNullOrEmpty(configUrl) && !configUrl.Contains("localhost"))
            {
                baseUrl = configUrl.TrimEnd('/');
            }
            else
            {
                var allowedOrigins = config?.GetSection("Cors:AllowedOrigins").Get<string[]>();
                var publicOrigin = allowedOrigins?.FirstOrDefault(o => o.StartsWith("https://") && !o.Contains("localhost"));
                baseUrl = !string.IsNullOrEmpty(publicOrigin) ? publicOrigin.TrimEnd('/') : "https://khadamawy.eis-dev.com";
            }
        }
        else if (baseUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
        {
            baseUrl = "https://" + baseUrl.Substring(7);
        }
        return baseUrl;
    }

    [HttpPut("services/{id}")]
    public async Task<IActionResult> UpdateService(int id, [FromBody] ServiceDto dto)
    {
        var service = await _context.Services.FindAsync(id);
        if (service == null) return NotFound(ApiResponse<bool>.Fail("الخدمة غير موجودة"));

        service.UpdateDetails(
            dto.Title, 
            dto.Description, 
            dto.Address, 
            dto.Price,
            dto.Phone1,
            dto.Phone2,
            dto.WhatsApp,
            dto.Facebook,
            dto.Telegram,
            dto.WorkDays,
            dto.WorkHours,
            dto.Specialization,
            dto.SpecializationId
        );

        if (dto.CategoryId.HasValue || dto.SubCategoryId.HasValue)
        {
            service.SetCategory(dto.CategoryId, dto.SubCategoryId);
        }

        if (dto.CityId.HasValue)
        {
            service.UpdateLocation(dto.CityId);
        }

        // Handle service image update, renaming, and cleanup
        var oldImageName = service.ImageUrl;
        var newImage = dto.Images?.FirstOrDefault();
        var cleanNewImage = ImageNamingHelper.ExtractFileName(newImage);

        if (!string.IsNullOrEmpty(cleanNewImage) && cleanNewImage != oldImageName)
        {
            // Delete old file
            if (!string.IsNullOrEmpty(oldImageName))
            {
                _imageStorage.DeleteFile("services", oldImageName);
            }

            // Rename the new temp file to the standard format
            var categoryIdVal = service.SubCategoryId ?? service.CategoryId ?? dto.SubCategoryId ?? dto.CategoryId ?? 0;
            var targetName = $"s_{categoryIdVal}_{service.Id}";
            var finalName = ImageNamingHelper.RenameImage(cleanNewImage, "services", targetName);
            service.SetImage(finalName);
        }
        else if (string.IsNullOrEmpty(cleanNewImage) && !string.IsNullOrEmpty(oldImageName))
        {
            // If the image was cleared, delete the old file
            _imageStorage.DeleteFile("services", oldImageName);
            service.SetImage(null);
        }

        // Sync multiple images
        if (dto.Images != null || dto.MenuImages != null)
        {
            try
            {
                var existingImages = await _context.ServiceImages.Where(img => img.ServiceId == service.Id).ToListAsync();
                _context.ServiceImages.RemoveRange(existingImages);

                if (dto.Images != null)
                {
                    int order = 0;
                    foreach (var rawImgUrl in dto.Images.Distinct())
                    {
                        if (!string.IsNullOrWhiteSpace(rawImgUrl))
                        {
                            var cleanUrl = ImageNamingHelper.ExtractFileName(rawImgUrl) ?? rawImgUrl;
                            await _context.ServiceImages.AddAsync(new ServiceImage(service.Id, cleanUrl, order, order == 0, isMenu: false));
                            order++;
                        }
                    }
                }

                if (dto.MenuImages != null)
                {
                    int menuOrder = 0;
                    foreach (var rawImgUrl in dto.MenuImages.Distinct())
                    {
                        if (!string.IsNullOrWhiteSpace(rawImgUrl))
                        {
                            var cleanUrl = ImageNamingHelper.ExtractFileName(rawImgUrl) ?? rawImgUrl;
                            await _context.ServiceImages.AddAsync(new ServiceImage(service.Id, cleanUrl, menuOrder, isMain: false, isMenu: true));
                            menuOrder++;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[AdminController.UpdateService] Error syncing service images: {ex.Message}");
            }
        }

        await _context.SaveChangesAsync();
        return Ok(ApiResponse<bool>.Succeed(true));
    }

    [HttpDelete("services/{id}")]
    public async Task<IActionResult> DeleteService(int id)
    {
        var service = await _context.Services
            .Include(s => s.Images)
            .FirstOrDefaultAsync(s => s.Id == id);
        if (service == null) return NotFound(ApiResponse<bool>.Fail("الخدمة غير موجودة"));

        var currentUserId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        service.Reject("تم الحذف بواسطة المدير");
        service.IsDeleted = true;
        service.DeletedAt = DateTime.UtcNow;
        service.DeletedBy = currentUserId;

        if (service.Images != null && service.Images.Any())
        {
            foreach (var img in service.Images)
            {
                img.IsDeleted = true;
                img.DeletedAt = DateTime.UtcNow;
                img.DeletedBy = currentUserId;
            }
        }

        if (!string.IsNullOrEmpty(service.ImageUrl))
        {
            try
            {
                var cleanImageName = ImageNamingHelper.ExtractFileName(service.ImageUrl);
                if (!string.IsNullOrEmpty(cleanImageName))
                {
                    _imageStorage.DeleteFile("services", cleanImageName);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[AdminController.DeleteService] Error deleting service image: {ex.Message}");
            }
        }

        await _context.SaveChangesAsync();
        return Ok(ApiResponse<bool>.Succeed(true, "تم حذف الخدمة بنجاح"));
    }

    [HttpGet("audit-logs/recent")]
    public async Task<IActionResult> GetRecentAuditLogs()
    {
        var logs = await _context.AuditLogs
            .OrderByDescending(l => l.CreatedAt)
            .Take(10)
            .Select(l => new
            {
                Id = l.Id,
                Title = l.Action, // Using Action as title
                Time = l.CreatedAt.ToString("yyyy-MM-dd HH:mm"),
                Icon = "fa-solid fa-list-ul" // Generic icon
            })
            .ToListAsync();

        return Ok(ApiResponse<List<object>>.Succeed(logs.Cast<object>().ToList()));
    }

    [HttpGet("services/edit-requests")]
    public async Task<IActionResult> GetEditRequests([FromQuery] string? status)
    {
        var result = await _mediator.Send(new GetServiceEditRequestsQuery { Status = status });
        return Ok(ApiResponse<List<ServiceEditRequestDto>>.Succeed(result));
    }

    [HttpPost("services/edit-requests/{id}/status")]
    public async Task<IActionResult> UpdateEditRequestStatus(int id, [FromBody] UpdateServiceEditRequestCommand command)
    {
        if (id != command.RequestId) return BadRequest("ID mismatch");
        var result = await _mediator.Send(command);
        if (!result) return NotFound();
        return Ok(ApiResponse<bool>.Succeed(true));
    }
}

public class TestFacebookPostRequest
{
    public string? Message { get; set; }
}
