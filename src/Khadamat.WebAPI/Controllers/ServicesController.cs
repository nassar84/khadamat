using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Khadamat.Application.Common.Models;
using Khadamat.Application.DTOs;
using Khadamat.Application.Features.Services.Queries;
using Khadamat.Application.Features.Services.Commands;
using Microsoft.AspNetCore.Authorization;
using System.Security.Claims;
using System.Threading.Tasks;
using MediatR;
using Khadamat.Infrastructure.Persistence;
using Khadamat.Infrastructure.Services;
using Khadamat.Infrastructure.Identity;
using Khadamat.Domain.Common;
using Microsoft.AspNetCore.Identity;
using System.IO;
using System.Linq;
using System.Collections.Generic;

namespace Khadamat.WebAPI.Controllers;

[ApiController]
[Route("v1/services")]
public class ServicesController : ControllerBase
{
    private readonly IMediator _mediator;
    private readonly KhadamatDbContext _context;
    private readonly Khadamat.Application.Interfaces.IImageStorageService _imageStorage;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly RoleManager<IdentityRole> _roleManager;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly Khadamat.Application.Interfaces.IServiceCardService _serviceCardService;
    private readonly Khadamat.Application.Interfaces.INotificationService _notificationService;

    public ServicesController(
        IMediator mediator, 
        KhadamatDbContext context, 
        Khadamat.Application.Interfaces.IImageStorageService imageStorage,
        UserManager<ApplicationUser> userManager,
        RoleManager<IdentityRole> roleManager,
        IServiceScopeFactory scopeFactory,
        Khadamat.Application.Interfaces.IServiceCardService serviceCardService,
        Khadamat.Application.Interfaces.INotificationService notificationService)
    {
        _mediator = mediator;
        _context = context;
        _imageStorage = imageStorage;
        _userManager = userManager;
        _roleManager = roleManager;
        _scopeFactory = scopeFactory;
        _serviceCardService = serviceCardService;
        _notificationService = notificationService;
    }

    [HttpGet]
    public async Task<IActionResult> GetServices([FromQuery] GetServiceQuery query)
    {
        var result = await _mediator.Send(query);
        return Ok(result);
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetServiceById(int id)
    {
        var result = await _mediator.Send(new GetServiceByIdQuery(id));
        if (result == null) return NotFound();

        try
        {
            var modeInfo = await _context.Services
                .AsNoTracking()
                .Where(s => s.Id == id)
                .Select(s => new
                {
                    s.InteractionMode,
                    CategoryMode = s.Category != null ? s.Category.DefaultInteractionMode : null,
                    MainCategoryMode = s.Category != null && s.Category.MainCategory != null
                        ? s.Category.MainCategory.DefaultInteractionMode
                        : (s.SubCategory != null && s.SubCategory.Category != null && s.SubCategory.Category.MainCategory != null
                            ? s.SubCategory.Category.MainCategory.DefaultInteractionMode
                            : null)
                })
                .FirstOrDefaultAsync();

            if (modeInfo != null)
            {
                result.InteractionMode = modeInfo.InteractionMode;
                result.CategoryDefaultInteractionMode = modeInfo.CategoryMode;
                result.MainCategoryDefaultInteractionMode = modeInfo.MainCategoryMode;
            }
        }
        catch { }

        // Check if current user favorited this service
        var userId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!string.IsNullOrEmpty(userId))
        {
            try
            {
                result.IsFavorite = await _context.Favorites.AnyAsync(f => f.UserId == userId && f.ServiceId == id);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[GetServiceById] Favorite check error: {ex.Message}");
            }
        }

        if (!string.IsNullOrWhiteSpace(result.FacebookVideoUrl) && IsFacebookShortOrShareUrl(result.FacebookVideoUrl))
        {
            var resolvedUrl = await ResolveFacebookVideoUrlAsync(result.FacebookVideoUrl);
            if (!string.IsNullOrWhiteSpace(resolvedUrl) && resolvedUrl != result.FacebookVideoUrl)
            {
                result.FacebookVideoUrl = resolvedUrl;
                try
                {
                    await _context.Services
                        .Where(s => s.Id == id)
                        .ExecuteUpdateAsync(s => s.SetProperty(x => x.FacebookVideoUrl, resolvedUrl));
                }
                catch { }
            }
        }

        return Ok(result);
    }

    private static bool IsFacebookShortOrShareUrl(string url)
    {
        return url.Contains("facebook.com/share/", StringComparison.OrdinalIgnoreCase)
            || url.Contains("fb.watch/", StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<string> ResolveFacebookVideoUrlAsync(string url)
    {
        try
        {
            using var handler = new HttpClientHandler { AllowAutoRedirect = false };
            using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(5) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36");

            var currentUrl = url.Trim();
            for (int i = 0; i < 3; i++)
            {
                using var response = await client.GetAsync(currentUrl, HttpCompletionOption.ResponseHeadersRead);
                var status = (int)response.StatusCode;
                if (status >= 300 && status < 400 && response.Headers.Location != null)
                {
                    var nextUrl = response.Headers.Location.IsAbsoluteUri
                        ? response.Headers.Location.ToString()
                        : new Uri(new Uri(currentUrl), response.Headers.Location).ToString();

                    if (nextUrl.Contains("facebook.com/login", StringComparison.OrdinalIgnoreCase))
                        break;

                    currentUrl = nextUrl;
                    if (!IsFacebookShortOrShareUrl(currentUrl))
                        break;
                }
                else
                {
                    break;
                }
            }
            return currentUrl;
        }
        catch
        {
            return url;
        }
    }

    /// <summary>
    /// Check whether a phone number is already registered with any existing service.
    /// Returns details of any matching services so admin/user can see if it's already linked.
    /// </summary>
    [HttpGet("check-phone")]
    [AllowAnonymous]
    public async Task<IActionResult> CheckPhone([FromQuery] string phone, [FromQuery] int? excludeServiceId = null)
    {
        if (string.IsNullOrWhiteSpace(phone))
        {
            return Ok(new List<ServicePhoneLookupDto>());
        }

        var digits = new string(phone.Where(char.IsDigit).ToArray());
        if (digits.Length < 7)
        {
            return Ok(new List<ServicePhoneLookupDto>());
        }

        // Match using the last 9 digits (handles 010..., 2010..., +2010...) or full digits if shorter
        var suffix = digits.Length >= 9 ? digits.Substring(digits.Length - 9) : digits;

        var query = _context.Services.AsNoTracking()
            .Where(s => !s.IsDeleted);

        if (excludeServiceId.HasValue && excludeServiceId.Value > 0)
        {
            query = query.Where(s => s.Id != excludeServiceId.Value);
        }

        var matches = await query
            .Where(s =>
                (!string.IsNullOrEmpty(s.Phone1) && s.Phone1.Contains(suffix)) ||
                (!string.IsNullOrEmpty(s.Phone2) && s.Phone2.Contains(suffix)) ||
                (!string.IsNullOrEmpty(s.WhatsApp) && s.WhatsApp.Contains(suffix)))
            .Select(s => new ServicePhoneLookupDto
            {
                Id = s.Id,
                Title = s.Name,
                CategoryName = s.Category != null ? s.Category.Name : null,
                SubCategoryName = s.SubCategory != null ? s.SubCategory.Name : null,
                MainCategoryName = s.Category != null && s.Category.MainCategory != null
                    ? s.Category.MainCategory.Name
                    : (s.SubCategory != null && s.SubCategory.Category != null && s.SubCategory.Category.MainCategory != null
                        ? s.SubCategory.Category.MainCategory.Name
                        : null),
                CityName = s.City != null ? s.City.City_Name_AR : null,
                GovernorateName = s.City != null && s.City.Governorate != null ? s.City.Governorate.Governorate_Name_AR : null,
                ProviderName = s.ProviderProfile != null ? s.ProviderProfile.BusinessName : null,
                Phone1 = s.Phone1,
                WhatsApp = s.WhatsApp,
                IsApproved = s.Approved,
                CreatedAt = s.CreatedAt,
                ImageUrl = s.ImageUrl
            })
            .Take(5)
            .ToListAsync();

        return Ok(matches);
    }

    [HttpPost]
    [Authorize]
    public async Task<IActionResult> CreateService([FromBody] CreateServiceCommand command)
    {
        var currentUserId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value
            ?? User.FindFirst("sub")?.Value;
        if (string.IsNullOrEmpty(currentUserId)) return Unauthorized();

        var isAdmin = User.IsInRole("Admin") || User.IsInRole("SuperAdmin") || User.IsInRole("SystemAdmin")
            || User.Claims.Any(c => (c.Type == ClaimTypes.Role || c.Type == "role" || c.Type.EndsWith("/role")) 
                                    && (c.Value == "SuperAdmin" || c.Value == "SystemAdmin" || c.Value == "Admin"));

        if (!isAdmin)
        {
            var currentUser = await _userManager.FindByIdAsync(currentUserId);
            if (currentUser != null && (currentUser.Role == Domain.Enums.UserRole.SuperAdmin || currentUser.Role == Domain.Enums.UserRole.SystemAdmin))
            {
                isAdmin = true;
            }
        }

        string? targetUserId = null;
        bool isNewUserCreated = false;
        string? resolvedPhone = null;

        if (!isAdmin)
        {
            command.ProviderProfileId = null;
            command.AutoApprove = false;
            command.UserId = currentUserId;
            targetUserId = currentUserId;
        }
        else
        {
            // 0. If Admin explicitly selected a user by UserId
            if (!string.IsNullOrWhiteSpace(command.UserId))
            {
                var selectedUser = await _userManager.Users
                    .FirstOrDefaultAsync(u => u.Id == command.UserId && !u.IsDeleted);

                if (selectedUser != null)
                {
                    targetUserId = selectedUser.Id;
                    resolvedPhone = !string.IsNullOrWhiteSpace(selectedUser.PhoneNumber)
                        ? selectedUser.PhoneNumber
                        : (!string.IsNullOrWhiteSpace(selectedUser.UserName) ? selectedUser.UserName : command.Phone1);

                    if (!selectedUser.IsProvider || !selectedUser.IsVerified)
                    {
                        selectedUser.IsProvider = true;
                        selectedUser.IsVerified = true;
                        await _userManager.UpdateAsync(selectedUser);
                    }

                    try
                    {
                        if (_roleManager != null && !await _roleManager.RoleExistsAsync("Provider"))
                        {
                            await _roleManager.CreateAsync(new IdentityRole("Provider"));
                        }
                        if (!await _userManager.IsInRoleAsync(selectedUser, "Provider"))
                        {
                            await _userManager.AddToRoleAsync(selectedUser, "Provider");
                        }
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[CreateService] Role assignment warning for selected user: {ex.Message}");
                    }
                }
            }

            // 1. If Admin explicitly selected an existing provider profile (fallback / backward-compatibility)
            if (string.IsNullOrEmpty(targetUserId) && command.ProviderProfileId.HasValue && command.ProviderProfileId.Value > 0)
            {
                var profile = await _context.ProviderProfiles.FindAsync(command.ProviderProfileId.Value);
                // If it's a specific provider (not the default "إدارة خدماوي" placeholder), link to that provider:
                bool isDefaultAdminProfile = profile?.BusinessName != null && profile.BusinessName.Contains("إدارة خدماوي");
                if (profile != null && !isDefaultAdminProfile && !string.IsNullOrEmpty(profile.UserId))
                {
                    targetUserId = profile.UserId;
                    resolvedPhone = profile.ContactNumber;
                }
            }

            // 2. If no target user resolved yet, search by contact phone number
            if (string.IsNullOrEmpty(targetUserId))
            {
                var rawPhone = !string.IsNullOrWhiteSpace(command.Phone1) ? command.Phone1 :
                               (!string.IsNullOrWhiteSpace(command.WhatsApp) ? command.WhatsApp : command.Phone2);

                var normalizedPhone = !string.IsNullOrWhiteSpace(rawPhone) ? PhoneNumberHelper.NormalizeDigits(rawPhone) : null;

                if (!string.IsNullOrWhiteSpace(normalizedPhone))
                {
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

                    // Search existing users in the system (ignoring soft-deleted)
                    var allUsers = await _userManager.Users.Where(u => !u.IsDeleted).ToListAsync();
                    var existingUser = allUsers.FirstOrDefault(u =>
                        (!string.IsNullOrEmpty(u.PhoneNumber) && new string(u.PhoneNumber.Where(char.IsDigit).ToArray()).EndsWith(suffix9)) ||
                        (!string.IsNullOrEmpty(u.UserName) && new string(u.UserName.Where(char.IsDigit).ToArray()).EndsWith(suffix9)));

                    if (existingUser != null)
                    {
                        // User found: Link service to this user
                        targetUserId = existingUser.Id;
                        resolvedPhone = existingUser.PhoneNumber ?? existingUser.UserName ?? standardPhone;
                        bool needsUserUpdate = false;
                        if (string.IsNullOrWhiteSpace(existingUser.PhoneNumber) && !string.IsNullOrWhiteSpace(standardPhone))
                        {
                            existingUser.PhoneNumber = standardPhone;
                            existingUser.PhoneNumberConfirmed = true;
                            needsUserUpdate = true;
                        }
                        if (string.IsNullOrWhiteSpace(existingUser.WhatsApp) && !string.IsNullOrWhiteSpace(standardPhone))
                        {
                            existingUser.WhatsApp = !string.IsNullOrWhiteSpace(command.WhatsApp)
                                ? PhoneNumberHelper.NormalizeForWhatsApp(command.WhatsApp)
                                : PhoneNumberHelper.NormalizeForWhatsApp(standardPhone);
                            needsUserUpdate = true;
                        }
                        if (!existingUser.IsProvider || !existingUser.IsVerified)
                        {
                            existingUser.IsProvider = true;
                            existingUser.IsVerified = true;
                            needsUserUpdate = true;
                        }
                        if (needsUserUpdate)
                        {
                            await _userManager.UpdateAsync(existingUser);
                        }

                        try
                        {
                            if (_roleManager != null && !await _roleManager.RoleExistsAsync("Provider"))
                            {
                                await _roleManager.CreateAsync(new IdentityRole("Provider"));
                            }
                            if (!await _userManager.IsInRoleAsync(existingUser, "Provider"))
                            {
                                await _userManager.AddToRoleAsync(existingUser, "Provider");
                            }
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"[CreateService] Role assignment warning for existing user: {ex.Message}");
                        }
                    }
                    else
                    {
                        // User NOT found: Create new user with username = phone and default password "Khadamat123"
                        var initialMainImage = command.Images?.FirstOrDefault(img => !string.IsNullOrWhiteSpace(img));
                        var cleanInitialImage = ImageNamingHelper.ExtractFileName(initialMainImage);

                        var newUser = new ApplicationUser
                        {
                            UserName = standardPhone,
                            PhoneNumber = standardPhone,
                            Email = $"{standardPhone}@khadamawy.com",
                            FullName = !string.IsNullOrWhiteSpace(command.Title) ? command.Title.Trim() : "مزود خدمة",
                            CityId = command.CityId,
                            Role = Domain.Enums.UserRole.User,
                            IsProvider = true,
                            IsActive = true,
                            IsVerified = true,
                            EmailConfirmed = true,
                            PhoneNumberConfirmed = true,
                            ProfileImageUrl = cleanInitialImage,
                            WhatsApp = !string.IsNullOrWhiteSpace(command.WhatsApp) 
                                ? PhoneNumberHelper.NormalizeForWhatsApp(command.WhatsApp) 
                                : PhoneNumberHelper.NormalizeForWhatsApp(standardPhone),
                            CreatedAt = DateTime.UtcNow
                        };

                        var softDeleted = await _userManager.Users
                            .IgnoreQueryFilters()
                            .Where(u => u.IsDeleted && (u.UserName == standardPhone || u.NormalizedUserName == standardPhone.ToUpperInvariant() || u.PhoneNumber == standardPhone))
                            .ToListAsync();
                        foreach (var oldUser in softDeleted)
                        {
                            var suffix = $"_del_{DateTime.UtcNow.Ticks}";
                            if (!string.IsNullOrEmpty(oldUser.UserName))
                            {
                                oldUser.UserName = $"{oldUser.UserName}{suffix}";
                                oldUser.NormalizedUserName = oldUser.UserName.ToUpperInvariant();
                            }
                            if (!string.IsNullOrEmpty(oldUser.PhoneNumber))
                            {
                                oldUser.PhoneNumber = $"{oldUser.PhoneNumber}{suffix}";
                            }
                            await _userManager.UpdateAsync(oldUser);
                        }

                        var createResult = await _userManager.CreateAsync(newUser, standardPhone);
                        if (createResult.Succeeded)
                        {
                            targetUserId = newUser.Id;
                            isNewUserCreated = true;
                            resolvedPhone = standardPhone;

                            try
                            {
                                if (_roleManager != null && !await _roleManager.RoleExistsAsync("User"))
                                {
                                    await _roleManager.CreateAsync(new IdentityRole("User"));
                                }
                                if (!await _userManager.IsInRoleAsync(newUser, "User"))
                                {
                                    await _userManager.AddToRoleAsync(newUser, "User");
                                }

                                if (_roleManager != null && !await _roleManager.RoleExistsAsync("Provider"))
                                {
                                    await _roleManager.CreateAsync(new IdentityRole("Provider"));
                                }
                                if (!await _userManager.IsInRoleAsync(newUser, "Provider"))
                                {
                                    await _userManager.AddToRoleAsync(newUser, "Provider");
                                }
                            }
                            catch (Exception ex)
                            {
                                Console.WriteLine($"[CreateService] Role assignment warning for new user: {ex.Message}");
                            }
                        }
                        else
                        {
                            var errorDescs = string.Join(", ", createResult.Errors.Select(e => e.Description));
                            Console.WriteLine($"[CreateService] CreateAsync failed for {standardPhone}: {errorDescs}");

                            // Fallback to find if username or email collided
                            var fallbackUser = await _userManager.FindByNameAsync(standardPhone)
                                               ?? await _userManager.FindByEmailAsync($"{standardPhone}@khadamawy.com");
                            if (fallbackUser != null)
                            {
                                targetUserId = fallbackUser.Id;
                                resolvedPhone = fallbackUser.PhoneNumber ?? fallbackUser.UserName ?? standardPhone;
                                if (!fallbackUser.IsProvider || !fallbackUser.IsVerified)
                                {
                                    fallbackUser.IsProvider = true;
                                    fallbackUser.IsVerified = true;
                                    await _userManager.UpdateAsync(fallbackUser);
                                }
                            }
                            else
                            {
                                targetUserId = currentUserId;
                            }
                        }
                    }
                }
            }

            command.UserId = targetUserId ?? currentUserId;

            // Link to the user's provider profile if one already exists; otherwise set to null so CreateServiceHandler creates a fresh one for this user!
            if (!string.IsNullOrEmpty(targetUserId))
            {
                var userProfile = await _context.ProviderProfiles.FirstOrDefaultAsync(p => p.UserId == targetUserId && !p.IsDeleted);
                command.ProviderProfileId = userProfile?.Id;
            }
        }

        var serviceId = await _mediator.Send(command);
        
        // Handle service image renaming to s_{CategoryId}_{ServiceId}.ext and sync ServiceImages
        var service = await _context.Services.FindAsync(serviceId);
        if (service != null && !string.IsNullOrEmpty(service.ImageUrl))
        {
            await RenameAndSyncServiceMainImageAsync(service, cleanOldImageName: null);
        }

        // If a new user was created for this service (or target user has no profile photo):
        // Set the service's main image as the user's personal profile picture
        if (!string.IsNullOrEmpty(targetUserId) && service != null && !string.IsNullOrEmpty(service.ImageUrl))
        {
            try
            {
                var targetUser = await _userManager.FindByIdAsync(targetUserId);
                if (targetUser != null && (isNewUserCreated || string.IsNullOrEmpty(targetUser.ProfileImageUrl)))
                {
                    var serviceImageClean = ImageNamingHelper.ExtractFileName(service.ImageUrl);
                    if (!string.IsNullOrEmpty(serviceImageClean))
                    {
                        var ext = Path.GetExtension(serviceImageClean);
                        var userImageName = $"u_{targetUser.Id}{ext}";

                        // Copy image file from services to users folder so it is available for user profile
                        try
                        {
                            var srcFile = _imageStorage.GetFilePath("services", serviceImageClean);
                            if (System.IO.File.Exists(srcFile))
                            {
                                var destFile = _imageStorage.GetFilePath("users", userImageName);
                                var destDir = Path.GetDirectoryName(destFile);
                                if (!string.IsNullOrEmpty(destDir) && !Directory.Exists(destDir))
                                {
                                    Directory.CreateDirectory(destDir);
                                }
                                System.IO.File.Copy(srcFile, destFile, overwrite: true);

                                // Also copy under serviceImageClean in users folder so both filenames are accessible
                                var altDestFile = _imageStorage.GetFilePath("users", serviceImageClean);
                                if (altDestFile != destFile)
                                {
                                    System.IO.File.Copy(srcFile, altDestFile, overwrite: true);
                                }
                            }
                        }
                        catch (Exception exCopy)
                        {
                            Console.WriteLine($"[CreateService] Warning copying service image to users folder: {exCopy.Message}");
                        }

                        targetUser.ProfileImageUrl = userImageName;
                        await _userManager.UpdateAsync(targetUser);

                        // Also update ProviderProfile.Photo if it exists
                        var providerProfile = await _context.ProviderProfiles.FirstOrDefaultAsync(p => p.UserId == targetUserId && !p.IsDeleted);
                        if (providerProfile != null)
                        {
                            providerProfile.Photo = service.ImageUrl;
                            await _context.SaveChangesAsync();
                        }
                    }
                }
            }
            catch (Exception exUserImg)
            {
                Console.WriteLine($"[CreateService] Warning setting user profile image: {exUserImg.Message}");
            }
        }

        // Auto-mark any matching provider nomination as "تم الانضمام"
        try
        {
            var phones = new List<string>();
            if (!string.IsNullOrWhiteSpace(command.Phone1)) phones.Add(command.Phone1);
            if (!string.IsNullOrWhiteSpace(command.WhatsApp)) phones.Add(command.WhatsApp);

            var phoneSuffixes = new HashSet<string>();
            foreach (var p in phones)
            {
                var d = new string(p.Where(char.IsDigit).ToArray());
                if (d.Length >= 9) phoneSuffixes.Add(d.Substring(d.Length - 9));
            }

            if (phoneSuffixes.Any())
            {
                var candidates = await _context.ProviderNominations
                    .Where(n => !n.IsDeleted && n.Status != "تم الانضمام")
                    .ToListAsync();

                bool changed = false;
                foreach (var cand in candidates)
                {
                    var cd = new string(cand.PhoneNumber.Where(char.IsDigit).ToArray());
                    var cs = cd.Length >= 9 ? cd.Substring(cd.Length - 9) : cd;
                    if (phoneSuffixes.Contains(cs))
                    {
                        cand.Status = "تم الانضمام";
                        cand.UpdatedAt = DateTime.UtcNow;
                        changed = true;
                    }
                }

                if (changed)
                {
                    await _context.SaveChangesAsync();
                }
            }
        }
        catch { /* Non-blocking */ }

        var baseUrl = GetBaseUrl();
        var serviceUrl = $"{baseUrl}/service/{serviceId}";
        var phoneForMsg = resolvedPhone ?? command.Phone1 ?? command.WhatsApp ?? "";
        var defaultPassword = !string.IsNullOrWhiteSpace(phoneForMsg) ? phoneForMsg : "Khadamat123";
        var serviceTitle = service?.Name ?? command.Title;

        var serviceImg = service?.ImageUrl;
        _ = Task.Run(async () =>
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var notificationService = scope.ServiceProvider.GetRequiredService<Khadamat.Application.Interfaces.INotificationService>();
                await notificationService.SendBroadcastAsync(
                    $"خدمة جديدة: {serviceTitle}",
                    $"تمت إضافة خدمة «{serviceTitle}» الآن على خدماوي",
                    "NewService",
                    $"/service/{serviceId}",
                    null, null, null, null,
                    serviceImg);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[CreateService] Broadcast notification error: {ex.Message}");
            }
        });

        var welcomeMessage =
            $"مرحباً بك في منصة وتطبيق خدماوي! 🌸\n" +
            $"تم إنشاء واعتماد خدمتك «{serviceTitle}» بنجاح 🎉\n\n" +
            $"بيانات تسجيل الدخول لحسابك كمزود خدمة:\n" +
            $"👤 اسم المستخدم (رقم الهاتف): {phoneForMsg}\n" +
            $"🔑 كلمة المرور الافتراضية: {defaultPassword}\n\n" +
            $"🔗 رابط صفحة خدمتك المباشر:\n{serviceUrl}\n\n" +
            $"📲 يمكنك تسجيل الدخول لإدارة خدمتك واستقبال طلبات العملاء.\n" +
            $"نتمنى لك كل التوفيق والنجاح! ✨";

        var whatsAppUrl = !string.IsNullOrWhiteSpace(phoneForMsg)
            ? PhoneNumberHelper.GetWhatsAppUrl(phoneForMsg, welcomeMessage)
            : null;

        // Send enriched In-App + FCM Push Notification to the target user if resolved
        if (!string.IsNullOrEmpty(targetUserId))
        {
            try
            {
                var notifService = HttpContext.RequestServices.GetService<Khadamat.Application.Interfaces.INotificationService>();
                if (notifService != null)
                {
                    await notifService.SendNotificationAsync(
                        targetUserId,
                        "بيانات الدخول واعتماد خدمتك 🔑🎉",
                        $"تهانينا! تم إنشاء واعتماد خدمتك «{serviceTitle}» بنجاح.\nاسم المستخدم: {phoneForMsg}\nكلمة المرور: {defaultPassword}\nرابط الخدمة: {serviceUrl}",
                        "ServiceApproved",
                        $"/service/{serviceId}",
                        service?.ImageUrl
                    );
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[CreateService] Notification dispatch error: {ex.Message}");
            }
        }

        // Auto-post welcome announcement to Facebook Page in background (non-blocking)
        _ = Task.Run(async () =>
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var fbService = scope.ServiceProvider.GetRequiredService<Khadamat.Application.Interfaces.IFacebookPostService>();
                await fbService.PostServiceWelcomeAsync(serviceId);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[CreateService] Facebook auto-post background error: {ex.Message}");
            }
        });

        // Notify Admins on their mobile devices if the new service requires approval
        if (!User.IsInRole("SuperAdmin") && !User.IsInRole("SystemAdmin") && !User.IsInRole("Admin"))
        {
            _ = NotifyAdminsAsync(
                "طلب اعتماد خدمة جديدة 📋",
                $"تمت إضافة خدمة جديدة «{serviceTitle}» وتنتظر المراجعة والاعتماد.",
                "ApprovalRequest",
                "/admin/approvals");
        }

        return CreatedAtAction(nameof(GetServiceById), new { id = serviceId }, new
        {
            id = serviceId,
            serviceId = serviceId,
            serviceTitle = serviceTitle,
            isNewUser = isNewUserCreated,
            userId = targetUserId,
            userName = phoneForMsg,
            phoneNumber = phoneForMsg,
            defaultPassword = defaultPassword,
            serviceUrl = serviceUrl,
            whatsAppUrl = whatsAppUrl,
            messageText = welcomeMessage
        });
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

    [HttpPut("{id}")]
    [Authorize]
    public async Task<IActionResult> UpdateService(int id, [FromBody] UpdateServiceCommand command)
    {
        var userId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (string.IsNullOrEmpty(userId)) return Unauthorized();

        var isAdmin = User.IsInRole("SuperAdmin") || User.IsInRole("Admin") || User.IsInRole("SystemAdmin");
        var isProvider = User.HasClaim("is_provider", "true");

        if (!isAdmin && !isProvider)
        {
            return Forbid();
        }

        if (id != command.Id) return BadRequest("ID mismatch");

        // 1. Get the current service from DB (before updating) to track the old image name
        var service = await _context.Services.FindAsync(id);
        if (service == null) return NotFound();
        
        var cleanOldImageName = ImageNamingHelper.ExtractFileName(service.ImageUrl);

        // 2. Send the update command
        try
        {
            command.UserId = userId;
            command.IsAdmin = isAdmin;
            var result = await _mediator.Send(command);
            
            if (!result) return NotFound();
        }
        catch (Exception ex)
        {
            var detail = ex.InnerException?.Message ?? ex.Message;
            Console.WriteLine($"[ServicesController.UpdateService] Error: {detail}");
            return StatusCode(500, new { message = detail });
        }

        // 3. Rename the newly uploaded temp file and clean up the old one
        try
        {
            var updatedService = await _context.Services.FindAsync(id);
            if (updatedService != null && !string.IsNullOrEmpty(updatedService.ImageUrl))
            {
                await RenameAndSyncServiceMainImageAsync(updatedService, cleanOldImageName);
            }
            else if (updatedService != null && string.IsNullOrEmpty(updatedService.ImageUrl) && !string.IsNullOrEmpty(cleanOldImageName))
            {
                // If the image was cleared, delete the old file
                _imageStorage.DeleteFile("services", cleanOldImageName);
            }
        }
        catch (Exception exImg)
        {
            Console.WriteLine($"[ServicesController.UpdateService] Image sync warning: {exImg.Message}");
        }

        // Regenerate and invalidate share card so social posts always reflect new data & images
        try
        {
            await _serviceCardService.GenerateCardAsync(id, force: true);
        }
        catch (Exception exCard)
        {
            Console.WriteLine($"[ServicesController.UpdateService] Card regen warning: {exCard.Message}");
        }

        return NoContent();
    }

    private async Task RenameAndSyncServiceMainImageAsync(Khadamat.Domain.Entities.Service service, string? cleanOldImageName)
    {
        var cleanNewImage = ImageNamingHelper.ExtractFileName(service.ImageUrl);
        if (string.IsNullOrEmpty(cleanNewImage)) return;

        // If the image hasn't changed, nothing to delete or rename
        if (!string.IsNullOrEmpty(cleanOldImageName) &&
            string.Equals(cleanNewImage, cleanOldImageName, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        // Delete the previous main image only when it's a different file
        if (!string.IsNullOrEmpty(cleanOldImageName))
        {
            _imageStorage.DeleteFile("services", cleanOldImageName);
        }

        var categoryIdVal = service.SubCategoryId ?? service.CategoryId ?? 0;
        var targetName = $"s_{categoryIdVal}_{service.Id}";
        var finalName = ImageNamingHelper.RenameImage(cleanNewImage, "services", targetName);

        bool changed = false;
        if (!string.IsNullOrEmpty(finalName) && !string.Equals(finalName, service.ImageUrl, StringComparison.Ordinal))
        {
            service.SetImage(finalName);
            changed = true;
        }

        // Sync ServiceImages rows so the gallery/details endpoint never points to the moved temp filename
        var targetImageUrl = !string.IsNullOrEmpty(finalName) ? finalName : cleanNewImage;
        var mainGalleryImages = await _context.ServiceImages
            .Where(img => img.ServiceId == service.Id && !img.IsMenu && (img.IsMain || img.ImageUrl == cleanNewImage))
            .ToListAsync();

        foreach (var img in mainGalleryImages)
        {
            if (!string.Equals(img.ImageUrl, targetImageUrl, StringComparison.Ordinal))
            {
                img.UpdateImageUrl(targetImageUrl);
                changed = true;
            }
        }

        if (changed)
        {
            await _context.SaveChangesAsync();
        }
    }

    [HttpGet("myservices")]
    [Authorize] // Changed from RequireProvider to allow applicants to see their pending services
    public async Task<IActionResult> GetMyServices([FromQuery] int page = 1)
    {
        var userId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (string.IsNullOrEmpty(userId)) return Unauthorized();

        var query = new GetProviderServicesQuery
        {
            UserId = userId,
            Page = page
        };

        var result = await _mediator.Send(query);
        return Ok(result);
    }
    [HttpGet("{id}/similar")]
    public async Task<IActionResult> GetSimilarServices(int id, [FromQuery] int count = 4)
    {
        var service = await _context.Services.AsNoTracking()
            .Where(s => s.Id == id)
            .Select(s => new {
                s.Id,
                s.CategoryId,
                s.SubCategoryId,
                s.CityId,
                GovernorateId = s.City != null ? (int?)s.City.GovernorateId : null
            })
            .FirstOrDefaultAsync();

        if (service == null) return NotFound();

        var items = new List<ServiceDto>();

        // 1. Same subcategory + same city
        if (service.SubCategoryId.HasValue && service.CityId.HasValue)
        {
            var query = new GetServiceQuery
            {
                SubCategoryId = service.SubCategoryId,
                CityId = service.CityId,
                PageSize = count + 2,
                IsApproved = true,
                ExcludeGovernment = true
            };
            var res = await _mediator.Send(query);
            items.AddRange(res.Items.Where(i => i.Id != id && !i.IsGovernment && items.All(x => x.Id != i.Id)).Take(count - items.Count));
        }

        // 2. Same category + same city
        if (items.Count < count && service.CategoryId.HasValue && service.CityId.HasValue)
        {
            var query = new GetServiceQuery
            {
                CategoryId = service.CategoryId,
                CityId = service.CityId,
                PageSize = count + 2,
                IsApproved = true,
                ExcludeGovernment = true
            };
            var res = await _mediator.Send(query);
            items.AddRange(res.Items.Where(i => i.Id != id && !i.IsGovernment && items.All(x => x.Id != i.Id)).Take(count - items.Count));
        }

        // 3. Same subcategory + same governorate
        if (items.Count < count && service.SubCategoryId.HasValue && service.GovernorateId.HasValue)
        {
            var query = new GetServiceQuery
            {
                SubCategoryId = service.SubCategoryId,
                GovernorateId = service.GovernorateId,
                PageSize = count + 2,
                IsApproved = true,
                ExcludeGovernment = true
            };
            var res = await _mediator.Send(query);
            items.AddRange(res.Items.Where(i => i.Id != id && !i.IsGovernment && items.All(x => x.Id != i.Id)).Take(count - items.Count));
        }

        // 4. Same category + same governorate
        if (items.Count < count && service.CategoryId.HasValue && service.GovernorateId.HasValue)
        {
            var query = new GetServiceQuery
            {
                CategoryId = service.CategoryId,
                GovernorateId = service.GovernorateId,
                PageSize = count + 2,
                IsApproved = true,
                ExcludeGovernment = true
            };
            var res = await _mediator.Send(query);
            items.AddRange(res.Items.Where(i => i.Id != id && !i.IsGovernment && items.All(x => x.Id != i.Id)).Take(count - items.Count));
        }

        // 5. Fallback: latest
        if (items.Count < count)
        {
            var query = new GetServiceQuery
            {
                SortBy = "latest",
                PageSize = count + 2,
                IsApproved = true,
                ExcludeGovernment = true
            };
            var res = await _mediator.Send(query);
            items.AddRange(res.Items.Where(i => i.Id != id && !i.IsGovernment && items.All(x => x.Id != i.Id)).Take(count - items.Count));
        }

        return Ok(new PaginatedResult<ServiceDto>(items, items.Count, 1, count));
    }

    [HttpPost("{id}/request-edit")]
    [Authorize]
    public async Task<IActionResult> RequestEdit(int id, [FromBody] CreateServiceEditRequestCommand command)
    {
        var userId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (string.IsNullOrEmpty(userId)) return Unauthorized();

        if (id != command.ServiceId) return BadRequest("ID mismatch");

        command.RequesterId = userId;
        var result = await _mediator.Send(command);
        
        if (!result) return NotFound();

        _ = NotifyAdminsAsync(
            "طلب تعديل خدمة ✏️",
            $"يوجد طلب تعديل جديد للخدمة رقم #{id} ينتظر المراجعة والاعتماد.",
            "ApprovalRequest",
            "/admin/approvals");

        return Ok(new { message = "تم إرسال طلب التعديل بنجاح" });
    }

    [HttpDelete("{id}")]
    [Authorize]
    public async Task<IActionResult> DeleteService(int id)
    {
        var userId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value
                     ?? User.FindFirst("sub")?.Value
                     ?? User.FindFirst("nameid")?.Value;
        if (string.IsNullOrEmpty(userId)) return Unauthorized();

        var service = await _context.Services
            .Include(s => s.ProviderProfile)
            .Include(s => s.Images)
            .FirstOrDefaultAsync(s => s.Id == id);

        if (service == null) return NotFound(new { message = "الخدمة غير موجودة" });

        // Check permission: Must be Admin OR the service owner
        var isAdmin = User.IsInRole("SuperAdmin") || User.IsInRole("SystemAdmin") || User.IsInRole("Admin");
        var isOwner = service.UserCreated == userId || 
                      (service.ProviderProfile != null && service.ProviderProfile.UserId == userId);

        if (!isAdmin && !isOwner)
        {
            return Forbid("لا تملك الصلاحية لحذف هذه الخدمة.");
        }

        // Perform Soft Delete
        service.Reject("تم حذف الخدمة");
        service.IsDeleted = true;
        service.DeletedAt = DateTime.UtcNow;
        service.DeletedBy = userId;

        // Also soft-delete any gallery images linked to this service
        if (service.Images != null && service.Images.Any())
        {
            foreach (var img in service.Images)
            {
                img.IsDeleted = true;
                img.DeletedAt = DateTime.UtcNow;
                img.DeletedBy = userId;
            }
        }

        // Clean up main image file if exists on disk (safely in try-catch so disk errors never block deletion)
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
                Console.WriteLine($"[ServicesController.DeleteService] Error deleting service image: {ex.Message}");
            }
        }

        await _context.SaveChangesAsync();
        return Ok(new { success = true, message = "تم حذف الخدمة بنجاح" });
    }

    private async Task NotifyAdminsAsync(string title, string message, string type, string link, string? imageUrl = null)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var notificationService = scope.ServiceProvider.GetRequiredService<Khadamat.Application.Interfaces.INotificationService>();
            await notificationService.SendBroadcastAsync(title, message, type, link, "SuperAdmin", null, null, null, imageUrl);
            await notificationService.SendBroadcastAsync(title, message, type, link, "SystemAdmin", null, null, null, imageUrl);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[ServicesController] Admin notification error: {ex.Message}");
        }
    }

    [HttpGet("contacts-vcf")]
    [Authorize(Roles = "SuperAdmin,Admin")]
    public async Task<IActionResult> ExportContactsVcf()
    {
        var services = await _context.Services
            .AsNoTracking()
            .Where(s => !string.IsNullOrWhiteSpace(s.Name) &&
                        (!string.IsNullOrWhiteSpace(s.Phone1) ||
                         !string.IsNullOrWhiteSpace(s.Phone2) ||
                         !string.IsNullOrWhiteSpace(s.WhatsApp)))
            .Select(s => new
            {
                s.Id,
                s.Name,
                s.Phone1,
                s.Phone2,
                s.WhatsApp,
                s.Address,
                s.Description,
                CategoryName = s.SubCategory != null && s.SubCategory.Category != null
                    ? s.SubCategory.Category.Name
                    : (s.Category != null ? s.Category.Name : null),
                CityName = s.City != null ? s.City.City_Name_AR : null
            })
            .ToListAsync();

        var sb = new System.Text.StringBuilder();
        var seenNumbers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var s in services)
        {
            var numbers = new List<(string Number, string Type)>();
            foreach (var (num, type) in new[] { (s.Phone1, "CELL"), (s.Phone2, "WORK"), (s.WhatsApp, "OTHER") })
            {
                if (string.IsNullOrWhiteSpace(num)) continue;
                var normalized = NormalizeValidPhone(num);
                if (normalized == null) continue;
                if (seenNumbers.Add(normalized))
                    numbers.Add((normalized, type));
            }

            if (numbers.Count == 0) continue;

            var name = CleanVcf(s.Name);
            sb.AppendLine("BEGIN:VCARD");
            sb.AppendLine("VERSION:3.0");
            sb.AppendLine($"FN:{name}");
            sb.AppendLine("ORG:خدماوى");
            sb.AppendLine("CATEGORIES:خدماوى");
            if (!string.IsNullOrWhiteSpace(s.CategoryName))
                sb.AppendLine($"TITLE:{CleanVcf(s.CategoryName)}");
            if (!string.IsNullOrWhiteSpace(s.Address) || !string.IsNullOrWhiteSpace(s.CityName))
            {
                var addr = CleanVcf(s.Address ?? "");
                var city = CleanVcf(s.CityName ?? "");
                sb.AppendLine($"ADR;TYPE=WORK:;;{addr};{city};;;");
            }
            sb.AppendLine($"URL:https://khadamawy.eis-dev.com/service/{s.Id}");
            if (!string.IsNullOrWhiteSpace(s.Description))
            {
                var desc = CleanVcf(s.Description);
                if (desc.Length > 200) desc = desc.Substring(0, 200) + "...";
                sb.AppendLine($"NOTE:{desc}");
            }
            foreach (var (num, type) in numbers)
            {
                sb.AppendLine($"TEL;TYPE={type}:{num}");
            }
            sb.AppendLine("END:VCARD");
        }

        var nominations = await _context.ProviderNominations
            .AsNoTracking()
            .Where(n => !n.IsDeleted &&
                        !string.IsNullOrWhiteSpace(n.ProviderName) &&
                        !string.IsNullOrWhiteSpace(n.PhoneNumber))
            .Select(n => new { n.ProviderName, n.PhoneNumber, n.Profession, n.City, n.Status, n.Notes })
            .ToListAsync();

        foreach (var n in nominations)
        {
            var normalized = NormalizeValidPhone(n.PhoneNumber);
            if (normalized == null || !seenNumbers.Add(normalized))
                continue;

            sb.AppendLine("BEGIN:VCARD");
            sb.AppendLine("VERSION:3.0");
            sb.AppendLine($"FN:{CleanVcf(n.ProviderName)} (ترشيح)");
            sb.AppendLine("ORG:خدماوى");
            sb.AppendLine("CATEGORIES:خدماوى,ترشيحات خدماوى");
            if (!string.IsNullOrWhiteSpace(n.Profession))
                sb.AppendLine($"TITLE:{CleanVcf(n.Profession)}");
            if (!string.IsNullOrWhiteSpace(n.City))
                sb.AppendLine($"ADR;TYPE=WORK:;;;{CleanVcf(n.City)};;;");

            var noteParts = new List<string> { $"ترشيح - الحالة: {CleanVcf(n.Status)}" };
            if (!string.IsNullOrWhiteSpace(n.Notes))
                noteParts.Add(CleanVcf(n.Notes));
            sb.AppendLine($"NOTE:{string.Join(" | ", noteParts)}");
            sb.AppendLine($"TEL;TYPE=CELL:{normalized}");
            sb.AppendLine("END:VCARD");
        }

        var bytes = System.Text.Encoding.UTF8.GetBytes(sb.ToString());
        return File(bytes, "text/vcard; charset=utf-8", "khadamawy_services.vcf");
    }

    private static string CleanVcf(string value)
        => value.Trim().Replace("\r", " ").Replace("\n", " ").Replace(";", "،");

    private static string? NormalizeValidPhone(string raw)
    {
        var trimmed = raw.Trim();
        var hasPlus = trimmed.StartsWith("+");
        var digits = new string(trimmed.Where(char.IsDigit).ToArray());
        if (digits.Length < 7 || digits.Length > 15)
            return null;
        if (digits.Distinct().Count() <= 1)
            return null;
        return hasPlus ? "+" + digits : digits;
    }
}
