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
    private readonly Khadamat.Application.Interfaces.IServiceCardService _serviceCardService;
    private readonly IServiceScopeFactory _scopeFactory;

    public AdminController(
        UserManager<ApplicationUser> userManager, 
        KhadamatDbContext context, 
        MediatR.IMediator mediator,
        INotificationService notificationService,
        Khadamat.Application.Interfaces.IImageStorageService imageStorage,
        Khadamat.Application.Interfaces.IServiceCardService serviceCardService,
        IServiceScopeFactory scopeFactory)
    {
        _userManager = userManager;
        _context = context;
        _mediator = mediator;
        _notificationService = notificationService;
        _imageStorage = imageStorage;
        _serviceCardService = serviceCardService;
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

    [HttpGet("users/lookup")]
    public async Task<ActionResult<ApiResponse<UserLookupPagedResult>>> LookupUsers(
        [FromQuery] string? q = null,
        [FromQuery] string? filter = "all",
        [FromQuery] int skip = 0,
        [FromQuery] int take = 30)
    {
        var currentUser = await _userManager.GetUserAsync(User);
        var currentUserRoles = currentUser != null ? await _userManager.GetRolesAsync(currentUser) : new List<string>();
        var currentUserRole = currentUserRoles.FirstOrDefault() ?? "Guest";
        var isSuperAdmin = currentUserRole == "SuperAdmin";

        skip = Math.Max(0, skip);
        take = Math.Clamp(take, 1, 100);

        // Batch-load lightweight user records (no N+1 queries)
        var rawUsers = await _context.Users
            .AsNoTracking()
            .Where(u => !u.IsDeleted)
            .Select(u => new
            {
                u.Id,
                u.FullName,
                u.UserName,
                u.Email,
                u.PhoneNumber,
                u.ProfileImageUrl,
                u.Gender,
                u.Role,
                u.IsProvider,
                u.IsActive,
                u.IsVerified,
                u.CityId,
                CityName = u.City != null ? u.City.City_Name_AR : null,
                GovernorateName = u.City != null && u.City.Governorate != null ? u.City.Governorate.Governorate_Name_AR : null,
                u.CreatedAt
            })
            .ToListAsync();

        // Batch-load Identity role names per user
        var userRolesMap = await (
            from ur in _context.UserRoles.AsNoTracking()
            join r in _context.Roles.AsNoTracking() on ur.RoleId equals r.Id
            select new { ur.UserId, RoleName = r.Name ?? "User" }
        ).ToListAsync();

        var roleByUserId = userRolesMap
            .GroupBy(x => x.UserId)
            .ToDictionary(g => g.Key, g => g.First().RoleName);

        // Batch-load provider profiles and service counts
        var profiles = await _context.ProviderProfiles
            .AsNoTracking()
            .Where(p => !p.IsDeleted)
            .Select(p => new { p.Id, p.UserId, p.BusinessName })
            .ToListAsync();

        var profileByUserId = profiles
            .Where(p => !string.IsNullOrEmpty(p.UserId))
            .GroupBy(p => p.UserId)
            .ToDictionary(g => g.Key, g => g.First());

        var serviceCountsByProvider = await _context.Services
            .AsNoTracking()
            .Where(s => !s.IsDeleted)
            .GroupBy(s => s.ProviderProfileId)
            .Select(g => new { ProviderProfileId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.ProviderProfileId, x => x.Count);

        var candidates = new List<(UserLookupDto Dto, int Score)>();
        var normalizedFilter = (filter ?? "all").Trim().ToLowerInvariant();
        var hasQuery = !string.IsNullOrWhiteSpace(q);

        foreach (var u in rawUsers)
        {
            var identityRole = roleByUserId.TryGetValue(u.Id, out var rName) ? rName : "User";

            bool canSee = isSuperAdmin
                || u.Id == currentUser?.Id
                || identityRole == "User"
                || identityRole == "Provider"
                || u.Role == UserRole.User;

            if (!canSee) continue;

            profileByUserId.TryGetValue(u.Id, out var prof);
            var servicesCount = (prof != null && serviceCountsByProvider.TryGetValue(prof.Id, out var cnt)) ? cnt : 0;

            bool isProviderUser = u.IsProvider || identityRole == "Provider";
            if (normalizedFilter == "providers" && !isProviderUser) continue;
            if (normalizedFilter == "clients" && isProviderUser) continue;
            if (normalizedFilter == "no_services" && servicesCount > 0) continue;

            int score = hasQuery
                ? SmartSearchHelper.ScoreUserMatch(q, u.FullName, u.PhoneNumber, u.UserName, u.Email, prof?.BusinessName, u.CityName)
                : 1;

            if (score <= 0) continue;

            candidates.Add((new UserLookupDto
            {
                Id = u.Id,
                FullName = u.FullName,
                UserName = u.UserName ?? string.Empty,
                Email = u.Email ?? string.Empty,
                PhoneNumber = u.PhoneNumber,
                ProfileImageUrl = u.ProfileImageUrl,
                Gender = u.Gender,
                Role = identityRole,
                IsProvider = u.IsProvider,
                IsActive = u.IsActive,
                IsVerified = u.IsVerified,
                CityId = u.CityId,
                CityName = u.CityName,
                GovernorateName = u.GovernorateName,
                ProviderProfileId = prof?.Id,
                BusinessName = prof?.BusinessName,
                ServicesCount = servicesCount,
                CreatedAt = u.CreatedAt
            }, score));
        }

        var ordered = hasQuery
            ? candidates.OrderByDescending(c => c.Score).ThenByDescending(c => c.Dto.IsActive).ThenByDescending(c => c.Dto.CreatedAt)
            : candidates.OrderByDescending(c => c.Dto.IsActive).ThenByDescending(c => c.Dto.CreatedAt);

        var totalCount = candidates.Count;
        var pageItems = ordered.Skip(skip).Take(take).Select(c => c.Dto).ToList();

        return Ok(ApiResponse<UserLookupPagedResult>.Succeed(new UserLookupPagedResult
        {
            Items = pageItems,
            TotalCount = totalCount,
            HasMore = skip + pageItems.Count < totalCount
        }));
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
            TotalUsers = await _userManager.Users
                .CountAsync(u => !u.IsDeleted && u.IsActive),
            InactiveUsers = await _userManager.Users
                .CountAsync(u => !u.IsDeleted && !u.IsActive),
            DeletedUsers = await _userManager.Users
                .IgnoreQueryFilters()
                .CountAsync(u => u.IsDeleted),
            AllUsers = await _userManager.Users
                .IgnoreQueryFilters()
                .CountAsync(),
            TotalProviders = await _context.ProviderProfiles
                .CountAsync(p => !p.IsDeleted && p.Verified &&
                    _context.Users.Any(u => u.Id == p.UserId && !u.IsDeleted && u.IsActive)),
            TotalServices = await _context.Services
                .CountAsync(s => !s.IsDeleted && s.Approved),
            PendingServices = await _context.Services
                .CountAsync(s => !s.IsDeleted && !s.Approved),
            DeletedServices = await _context.Services
                .IgnoreQueryFilters()
                .CountAsync(s => s.IsDeleted),
            AllServices = await _context.Services
                .IgnoreQueryFilters()
                .CountAsync(),
            TotalOrders = await _context.Orders
                .CountAsync(o => !o.IsDeleted && o.Status != OrderStatus.Pending && o.Status != OrderStatus.Cancelled)
        };

        return Ok(ApiResponse<AdminStatsDto>.Succeed(stats));
    }

    [HttpGet("stats/services")]
    public async Task<ActionResult<ApiResponse<List<AdminServiceDetailDto>>>> GetServiceStatsDetails([FromQuery] string filter = "all")
    {
        var query = _context.Services
            .IgnoreQueryFilters()
            .Include(s => s.Category)
                .ThenInclude(c => c!.MainCategory)
            .Include(s => s.SubCategory)
                .ThenInclude(sc => sc!.Category)
                    .ThenInclude(c => c!.MainCategory)
            .Include(s => s.City)
            .AsQueryable();

        query = filter?.ToLower() switch
        {
            "approved" => query.Where(s => !s.IsDeleted && s.Approved),
            "pending" => query.Where(s => !s.IsDeleted && !s.Approved),
            "deleted" => query.Where(s => s.IsDeleted),
            _ => query
        };

        var services = await query
            .OrderByDescending(s => s.CreatedAt)
            .Select(s => new
            {
                s.Id,
                Title = s.Name,
                CategoryName = s.SubCategory != null ? s.SubCategory.Name : (s.Category != null ? s.Category.Name : "-"),
                MainCategoryName = s.SubCategory != null && s.SubCategory.Category != null && s.SubCategory.Category.MainCategory != null
                    ? s.SubCategory.Category.MainCategory.Name
                    : (s.Category != null && s.Category.MainCategory != null ? s.Category.MainCategory.Name : "-"),
                CityName = s.City != null ? s.City.City_Name_AR : "-",
                s.Phone1,
                UserId = s.ProviderProfile != null ? s.ProviderProfile.UserId : "",
                s.Approved,
                s.IsDeleted,
                s.CreatedAt
            })
            .ToListAsync();

        var userIds = services.Select(s => s.UserId).Where(id => !string.IsNullOrEmpty(id)).Distinct().ToList();
        var users = await _userManager.Users
            .IgnoreQueryFilters()
            .Where(u => userIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => new { u.FullName, u.UserName });

        var result = services.Select(s =>
        {
            users.TryGetValue(s.UserId ?? "", out var u);
            return new AdminServiceDetailDto
            {
                Id = s.Id,
                Title = s.Title,
                CategoryName = s.CategoryName,
                MainCategoryName = s.MainCategoryName,
                ProviderName = u?.FullName ?? "-",
                UserName = u?.UserName ?? "-",
                Phone = s.Phone1,
                CityName = s.CityName,
                Approved = s.Approved,
                IsDeleted = s.IsDeleted,
                CreatedAt = s.CreatedAt
            };
        }).ToList();

        return Ok(ApiResponse<List<AdminServiceDetailDto>>.Succeed(result));
    }

    [HttpGet("stats/users")]
    public async Task<ActionResult<ApiResponse<List<AdminUserDetailDto>>>> GetUserStatsDetails([FromQuery] string filter = "all")
    {
        var query = _userManager.Users.IgnoreQueryFilters().AsQueryable();

        query = filter?.ToLower() switch
        {
            "active" => query.Where(u => !u.IsDeleted && u.IsActive),
            "inactive" => query.Where(u => !u.IsDeleted && !u.IsActive),
            "deleted" => query.Where(u => u.IsDeleted),
            _ => query
        };

        var result = await query
            .OrderByDescending(u => u.CreatedAt)
            .Select(u => new AdminUserDetailDto
            {
                Id = u.Id,
                FullName = u.FullName,
                UserName = u.UserName ?? "-",
                Email = u.Email ?? "-",
                PhoneNumber = u.PhoneNumber,
                Role = u.Role.ToString(),
                IsActive = u.IsActive,
                IsDeleted = u.IsDeleted,
                CreatedAt = u.CreatedAt
            })
            .ToListAsync();

        return Ok(ApiResponse<List<AdminUserDetailDto>>.Succeed(result));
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

        var suffix = $"_del_{DateTime.UtcNow.Ticks}";
        if (!string.IsNullOrEmpty(user.UserName))
        {
            user.UserName = $"{user.UserName}{suffix}";
            user.NormalizedUserName = user.UserName.ToUpperInvariant();
        }
        if (!string.IsNullOrEmpty(user.Email))
        {
            user.Email = $"{user.Email}{suffix}";
            user.NormalizedEmail = user.Email.ToUpperInvariant();
        }
        if (!string.IsNullOrEmpty(user.PhoneNumber))
        {
            user.PhoneNumber = $"{user.PhoneNumber}{suffix}";
        }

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
                return Ok(ApiResponse<string>.Succeed(result.PostId ?? "success", result.Message ?? "تم نشر كارت وترحيب الخدمة على فيسبوك بنجاح!"));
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
                return Ok(ApiResponse<string>.Succeed(result.PostId ?? "success", result.Message ?? "تم نشر المنشور التجريبي على فيسبوك بنجاح!"));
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
        var defaultPassword = !string.IsNullOrWhiteSpace(phoneForMsg) ? phoneForMsg : "Khadamat123";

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

        // Regenerate and invalidate share card so social posts always reflect new data & images
        try
        {
            await _serviceCardService.GenerateCardAsync(id, force: true);
        }
        catch (Exception exCard)
        {
            Console.WriteLine($"[AdminController.UpdateService] Card regen warning: {exCard.Message}");
        }

        return Ok(ApiResponse<bool>.Succeed(true));
    }

    [HttpPost("services/{id}/regenerate-card")]
    public async Task<IActionResult> RegenerateServiceCard(int id)
    {
        var service = await _context.Services.FindAsync(id);
        if (service == null) return NotFound(ApiResponse<string>.Fail("الخدمة غير موجودة"));

        var cardUrl = await _serviceCardService.GenerateCardAsync(id, force: true);
        if (string.IsNullOrEmpty(cardUrl))
        {
            return BadRequest(ApiResponse<string>.Fail("فشل توليد كارت الخدمة"));
        }

        var baseUrl = GetBaseUrl();
        var fullUrl = $"{baseUrl}/{cardUrl}";
        return Ok(ApiResponse<string>.Succeed(fullUrl, "تم تحديث وإعادة توليد كارت الخدمة بنجاح 🎴"));
    }

    [HttpPost("services/batch-regenerate-cards")]
    public async Task<IActionResult> BatchRegenerateCards([FromQuery] int maxCount = 50, [FromQuery] bool onlyStale = false)
    {
        var result = await _serviceCardService.BatchRegenerateCardsAsync(maxCount, onlyStale);
        return Ok(ApiResponse<BatchCardRegenResultDto>.Succeed(result, "اكتمل التحديث الدفعي لكروت الخدمات"));
    }

    [HttpPost("services/{id}/auto-assign-owner")]
    public async Task<IActionResult> AutoAssignServiceOwner(int id)
    {
        var service = await _context.Services
            .Include(s => s.City).ThenInclude(c => c!.Governorate)
            .FirstOrDefaultAsync(s => s.Id == id);
        if (service == null) return NotFound(ApiResponse<ServiceAssignmentResultDto>.Fail("الخدمة غير موجودة"));

        var rawPhone = !string.IsNullOrWhiteSpace(service.Phone1) ? service.Phone1 :
                       (!string.IsNullOrWhiteSpace(service.WhatsApp) ? service.WhatsApp : service.Phone2);

        if (string.IsNullOrWhiteSpace(rawPhone))
        {
            return BadRequest(ApiResponse<ServiceAssignmentResultDto>.Fail("لا يوجد رقم هاتف مسجل في بيانات الخدمة لإنشاء أو ربط الحساب به. يرجى تعديل الخدمة وإدخال رقم هاتف للتواصل أولاً."));
        }

        var normalizedPhone = PhoneNumberHelper.NormalizeDigits(rawPhone);
        if (string.IsNullOrWhiteSpace(normalizedPhone))
        {
            return BadRequest(ApiResponse<ServiceAssignmentResultDto>.Fail("رقم الهاتف المسجل في الخدمة غير صالح. يرجى التأكد من صحة رقم الهاتف."));
        }

        var digits = new string(normalizedPhone.Where(char.IsDigit).ToArray());
        var suffix9 = digits.Length >= 9 ? digits.Substring(digits.Length - 9) : digits;

        string standardPhone;
        if (digits.StartsWith("20") && digits.Length == 12)
            standardPhone = "0" + digits.Substring(2);
        else if (digits.StartsWith("0020") && digits.Length == 14)
            standardPhone = "0" + digits.Substring(4);
        else if (!digits.StartsWith("0") && digits.Length == 10 && (digits.StartsWith("10") || digits.StartsWith("11") || digits.StartsWith("12") || digits.StartsWith("15")))
            standardPhone = "0" + digits;
        else if (digits.StartsWith("0"))
            standardPhone = digits;
        else
            standardPhone = "0" + digits;

        // 1. Search for existing user with this phone number
        var allUsers = await _userManager.Users.Where(u => !u.IsDeleted).ToListAsync();
        var existingUser = allUsers.FirstOrDefault(u =>
            (!string.IsNullOrEmpty(u.PhoneNumber) && new string(u.PhoneNumber.Where(char.IsDigit).ToArray()).EndsWith(suffix9)) ||
            (!string.IsNullOrEmpty(u.UserName) && new string(u.UserName.Where(char.IsDigit).ToArray()).EndsWith(suffix9)));

        string targetUserId;
        bool isNewUserCreated = false;
        string resolvedPhone = standardPhone;
        string defaultPassword = !string.IsNullOrWhiteSpace(normalizedPhone) ? normalizedPhone : "Khadamat123";

        if (existingUser != null)
        {
            targetUserId = existingUser.Id;
            resolvedPhone = existingUser.PhoneNumber ?? existingUser.UserName ?? standardPhone;

            if (!existingUser.IsProvider)
            {
                existingUser.IsProvider = true;
                await _userManager.UpdateAsync(existingUser);
            }

            var roles = await _userManager.GetRolesAsync(existingUser);
            if (!roles.Contains("Provider"))
            {
                await _userManager.AddToRoleAsync(existingUser, "Provider");
            }

            if (!existingUser.CityId.HasValue && service.CityId.HasValue)
            {
                existingUser.CityId = service.CityId;
                await _userManager.UpdateAsync(existingUser);
            }
        }
        else
        {
            // 2. Create new user account automatically
            isNewUserCreated = true;
            var cleanInitialImage = ImageNamingHelper.ExtractFileName(service.ImageUrl);

            var newUser = new ApplicationUser
            {
                UserName = standardPhone,
                PhoneNumber = standardPhone,
                Email = $"{standardPhone}@khadamawy.com",
                FullName = !string.IsNullOrWhiteSpace(service.Name) ? service.Name.Trim() : "مزود خدمة",
                CityId = service.CityId,
                Role = Domain.Enums.UserRole.User,
                IsProvider = true,
                IsActive = true,
                IsVerified = true,
                EmailConfirmed = true,
                PhoneNumberConfirmed = true,
                ProfileImageUrl = cleanInitialImage,
                WhatsApp = !string.IsNullOrWhiteSpace(service.WhatsApp) 
                    ? PhoneNumberHelper.NormalizeForWhatsApp(service.WhatsApp) 
                    : PhoneNumberHelper.NormalizeForWhatsApp(standardPhone),
                CreatedAt = DateTime.UtcNow
            };

            var createResult = await _userManager.CreateAsync(newUser, defaultPassword);
            if (!createResult.Succeeded)
            {
                // Fallback check if user already existed by username/email
                var fallbackUser = await _userManager.FindByNameAsync(standardPhone)
                                   ?? await _userManager.FindByEmailAsync($"{standardPhone}@khadamawy.com");
                if (fallbackUser != null)
                {
                    targetUserId = fallbackUser.Id;
                    resolvedPhone = fallbackUser.PhoneNumber ?? fallbackUser.UserName ?? standardPhone;
                    isNewUserCreated = false;
                    if (!fallbackUser.IsProvider)
                    {
                        fallbackUser.IsProvider = true;
                        await _userManager.UpdateAsync(fallbackUser);
                    }
                }
                else
                {
                    var errors = string.Join(", ", createResult.Errors.Select(e => e.Description));
                    return BadRequest(ApiResponse<ServiceAssignmentResultDto>.Fail($"تعذر إنشاء حساب للمستخدم: {errors}"));
                }
            }
            else
            {
                targetUserId = newUser.Id;
                resolvedPhone = standardPhone;

                try
                {
                    await _userManager.AddToRoleAsync(newUser, "User");
                    await _userManager.AddToRoleAsync(newUser, "Provider");
                }
                catch { }

                // Copy service image to user profile photo if available
                if (!string.IsNullOrEmpty(cleanInitialImage))
                {
                    try
                    {
                        var ext = Path.GetExtension(cleanInitialImage);
                        var userImageName = $"u_{newUser.Id}{ext}";
                        var srcFile = _imageStorage.GetFilePath("services", cleanInitialImage);
                        if (System.IO.File.Exists(srcFile))
                        {
                            var destFile = _imageStorage.GetFilePath("users", userImageName);
                            var destDir = Path.GetDirectoryName(destFile);
                            if (!string.IsNullOrEmpty(destDir) && !Directory.Exists(destDir))
                            {
                                Directory.CreateDirectory(destDir);
                            }
                            System.IO.File.Copy(srcFile, destFile, overwrite: true);
                            newUser.ProfileImageUrl = userImageName;
                            await _userManager.UpdateAsync(newUser);
                        }
                    }
                    catch { }
                }
            }
        }

        // 3. Find or create ProviderProfile
        var providerProfile = await _context.ProviderProfiles.FirstOrDefaultAsync(p => p.UserId == targetUserId && !p.IsDeleted);
        if (providerProfile == null)
        {
            providerProfile = new ProviderProfile
            {
                UserId = targetUserId,
                BusinessName = !string.IsNullOrWhiteSpace(service.Name) ? service.Name : "مزود خدمة",
                ContactNumber = resolvedPhone,
                CityId = service.CityId,
                Verified = true,
                Photo = service.ImageUrl
            };
            providerProfile.CreatedAt = DateTime.UtcNow;
            _context.ProviderProfiles.Add(providerProfile);
            await _context.SaveChangesAsync();
        }
        else
        {
            if (string.IsNullOrWhiteSpace(providerProfile.ContactNumber)) providerProfile.ContactNumber = resolvedPhone;
            if (!providerProfile.CityId.HasValue && service.CityId.HasValue) providerProfile.CityId = service.CityId;
            if (string.IsNullOrEmpty(providerProfile.Photo) && !string.IsNullOrEmpty(service.ImageUrl)) providerProfile.Photo = service.ImageUrl;
        }

        // 4. Ensure active free subscription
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
            catch (Exception exSub)
            {
                Serilog.Log.Warning(exSub, "Auto-assign subscription warning in AutoAssignServiceOwner");
            }
        }

        // 5. Reassign service to this provider and ensure Approved
        service.ReassignOwner(providerProfile.Id, targetUserId);
        if (!service.Approved)
        {
            service.Approve();
        }
        await _context.SaveChangesAsync();

        // 6. Invalidate & generate updated share card for the service
        try
        {
            await _serviceCardService.GenerateCardAsync(service.Id, force: true);
        }
        catch (Exception exCard)
        {
            Console.WriteLine($"[AutoAssignServiceOwner] Warning generating card: {exCard.Message}");
        }

        // 7. Prepare welcome message & WhatsApp URL
        var baseUrl = GetBaseUrl();
        var serviceUrl = $"{baseUrl}/service/{service.Id}";

        var welcomeMessage =
            $"مرحباً بك في منصة وتطبيق خدماوي! 🌸\n" +
            $"تم اعتماد وتفعيل خدمتك «{service.Name}» بحسابك بنجاح 🌟\n\n" +
            $"بيانات تسجيل الدخول لحسابك كمزود خدمة:\n" +
            $"👤 اسم المستخدم (رقم الهاتف): {resolvedPhone}\n" +
            (isNewUserCreated ? $"🔑 كلمة المرور الافتراضية: {defaultPassword}\n\n" : "🔑 كلمة المرور: كلمة المرور الخاصة بحسابك المسجل\n\n") +
            $"🔗 رابط صفحة خدمتك المباشر:\n{serviceUrl}\n\n" +
            $"📲 يمكنك الآن تسجيل الدخول وإدارة خدمتك وتحديث بياناتها وصورها.\n" +
            $"نتمنى لك كل التوفيق والنجاح! ✨";

        var whatsAppUrl = !string.IsNullOrWhiteSpace(resolvedPhone)
            ? PhoneNumberHelper.GetWhatsAppUrl(resolvedPhone, welcomeMessage)
            : null;

        // 8. In-App + FCM Notification
        try
        {
            await _notificationService.SendNotificationAsync(
                targetUserId,
                "تم اعتماد وتفعيل خدمتك بنجاح 🌟",
                $"تم ربط واعتماد خدمتك «{service.Name}».\nاسم المستخدم: {resolvedPhone}\nرابط الخدمة: {serviceUrl}",
                "ServiceApproved",
                $"/service/{service.Id}",
                service.ImageUrl
            );
        }
        catch (Exception exNotif)
        {
            Console.WriteLine($"[AutoAssignServiceOwner] Notification error: {exNotif.Message}");
        }

        var resultDto = new ServiceAssignmentResultDto
        {
            ServiceId = service.Id,
            ServiceTitle = service.Name,
            IsNewUser = isNewUserCreated,
            UserId = targetUserId,
            UserName = resolvedPhone,
            PhoneNumber = resolvedPhone,
            DefaultPassword = isNewUserCreated ? defaultPassword : "حساب مسجل مسبقاً",
            ServiceUrl = serviceUrl,
            WhatsAppUrl = whatsAppUrl,
            MessageText = welcomeMessage
        };

        var successMsg = isNewUserCreated
            ? $"تم إنشاء حساب جديد برقم '{resolvedPhone}' وربط الخدمة به واعتمادها بنجاح 🌟"
            : $"تم ربط الخدمة بالحساب المسجل '{resolvedPhone}' واعتمادها بنجاح 🌟";

        return Ok(ApiResponse<ServiceAssignmentResultDto>.Succeed(resultDto, successMsg));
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
