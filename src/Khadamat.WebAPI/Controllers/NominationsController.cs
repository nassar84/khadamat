using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Khadamat.Domain.Entities;
using Khadamat.Domain.Common;
using Khadamat.Infrastructure.Persistence;
using Khadamat.Application.DTOs;
using System.Web;

namespace Khadamat.WebAPI.Controllers;

[ApiController]
[Route("v1/nominations")]
public class NominationsController : ControllerBase
{
    private readonly KhadamatDbContext _context;

    public NominationsController(KhadamatDbContext context)
    {
        _context = context;
    }

    /// <summary>
    /// Submit a provider nomination (can be submitted by any user or guest).
    /// </summary>
    [HttpPost]
    [AllowAnonymous]
    public async Task<IActionResult> Submit([FromBody] CreateNominationRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.ProviderName) || string.IsNullOrWhiteSpace(request.PhoneNumber))
        {
            return BadRequest(new { success = false, message = "يرجى كتابة اسم الحرفي/صاحب الخدمة ورقم هاتفه" });
        }

        var userId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        var userName = User.FindFirst(ClaimTypes.Name)?.Value;

        string effectiveProfession = request.Profession?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(effectiveProfession))
        {
            var profParts = new List<string>();
            if (!string.IsNullOrWhiteSpace(request.MainCategoryName)) profParts.Add(request.MainCategoryName.Trim());
            if (!string.IsNullOrWhiteSpace(request.CategoryName)) profParts.Add(request.CategoryName.Trim());
            if (!string.IsNullOrWhiteSpace(request.SubCategoryName)) profParts.Add(request.SubCategoryName.Trim());
            if (!string.IsNullOrWhiteSpace(request.ServiceName)) profParts.Add(request.ServiceName.Trim());
            effectiveProfession = profParts.Any() ? string.Join(" > ", profParts) : "صاحب خدمة / حرفي";
        }

        string? effectiveCity = request.City?.Trim();
        if (string.IsNullOrWhiteSpace(effectiveCity))
        {
            var locParts = new List<string>();
            if (!string.IsNullOrWhiteSpace(request.GovernorateName)) locParts.Add(request.GovernorateName.Trim());
            if (!string.IsNullOrWhiteSpace(request.CityName)) locParts.Add(request.CityName.Trim());
            if (!string.IsNullOrWhiteSpace(request.AreaDetail)) locParts.Add($"({request.AreaDetail.Trim()})");
            effectiveCity = locParts.Any() ? string.Join(" - ", locParts) : null;
        }

        var nomination = new ProviderNomination
        {
            ProviderName = request.ProviderName.Trim(),
            PhoneNumber = request.PhoneNumber.Trim(),
            Profession = effectiveProfession,
            City = effectiveCity,
            Notes = request.Notes?.Trim(),
            NominatedByUserId = userId,
            NominatedByName = !string.IsNullOrWhiteSpace(request.NominatedByName) ? request.NominatedByName.Trim() : userName,
            NominatedByPhone = request.NominatedByPhone?.Trim(),
            Status = "جديد",
            CreatedAt = DateTime.UtcNow
        };

        _context.ProviderNominations.Add(nomination);
        await _context.SaveChangesAsync();

        // Get admin whatsapp from settings safely
        string adminWhatsApp = "";
        try
        {
            var contactInfo = await _context.AppSettings.AsNoTracking()
                .Select(s => new { s.ContactWhatsApp, s.ContactPhone })
                .FirstOrDefaultAsync();
            adminWhatsApp = contactInfo?.ContactWhatsApp?.Trim() ?? "";
            if (string.IsNullOrWhiteSpace(adminWhatsApp))
            {
                adminWhatsApp = contactInfo?.ContactPhone?.Trim() ?? "";
            }
        }
        catch
        {
            // Fallback default admin phone if settings table has any read issue
            adminWhatsApp = "";
        }

        // Format message for sending to management
        string waMessage = $"*🌟 ترشيح صاحب خدمة جديد لمنصة خدماوي 🌟*\n\n" +
                           $"👤 *الاسم:* {nomination.ProviderName}\n" +
                           $"📞 *رقم الهاتف:* {nomination.PhoneNumber}\n" +
                           $"🔧 *المهنة / الخدمة:* {nomination.Profession}\n" +
                           (!string.IsNullOrWhiteSpace(nomination.City) ? $"📍 *المنطقة / المحافظة:* {nomination.City}\n" : "") +
                           (!string.IsNullOrWhiteSpace(nomination.Notes) ? $"📝 *ملاحظات:* {nomination.Notes}\n" : "") +
                           $"----------------------------\n" +
                           $"مقدم الترشيح: {(!string.IsNullOrWhiteSpace(nomination.NominatedByName) ? nomination.NominatedByName : "مستخدم خدماوي")}" +
                           (!string.IsNullOrWhiteSpace(nomination.NominatedByPhone) ? $" ({nomination.NominatedByPhone})" : "");

        string waLink = PhoneNumberHelper.GetWhatsAppUrl(adminWhatsApp, waMessage);

        return Ok(new
        {
            success = true,
            message = "تم تسجيل ترشيح صاحب الخدمة بنجاح!",
            nominationId = nomination.Id,
            whatsAppUrl = waLink,
            whatsAppMessage = waMessage
        });
    }

    /// <summary>
    /// Admin: List all provider nominations with filtering and statistics.
    /// </summary>
    [HttpGet]
    [Authorize(Roles = "Admin,SystemAdmin,SuperAdmin")]
    public async Task<IActionResult> GetAll(
        [FromQuery] string? query = null,
        [FromQuery] string? status = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50)
    {
        // Auto-sync: If any nomination has a service already created in the system, set status to "تم الانضمام"
        try
        {
            var pendingNominations = await _context.ProviderNominations
                .Where(n => !n.IsDeleted && n.Status != "تم الانضمام")
                .ToListAsync();

            if (pendingNominations.Any())
            {
                var activeServices = await _context.Services
                    .Where(s => !s.IsDeleted && (!string.IsNullOrEmpty(s.Phone1) || !string.IsNullOrEmpty(s.WhatsApp)))
                    .Select(s => new { s.Phone1, s.WhatsApp })
                    .ToListAsync();

                var serviceSuffixes = new HashSet<string>();
                foreach (var s in activeServices)
                {
                    if (!string.IsNullOrWhiteSpace(s.Phone1))
                    {
                        var d = new string(s.Phone1.Where(char.IsDigit).ToArray());
                        if (d.Length >= 9) serviceSuffixes.Add(d.Substring(d.Length - 9));
                    }
                    if (!string.IsNullOrWhiteSpace(s.WhatsApp))
                    {
                        var d = new string(s.WhatsApp.Where(char.IsDigit).ToArray());
                        if (d.Length >= 9) serviceSuffixes.Add(d.Substring(d.Length - 9));
                    }
                }

                bool hasChanges = false;
                foreach (var nom in pendingNominations)
                {
                    var nomDigits = new string(nom.PhoneNumber.Where(char.IsDigit).ToArray());
                    var nomSuffix = nomDigits.Length >= 9 ? nomDigits.Substring(nomDigits.Length - 9) : nomDigits;

                    if (!string.IsNullOrEmpty(nomSuffix) && serviceSuffixes.Contains(nomSuffix))
                    {
                        nom.Status = "تم الانضمام";
                        nom.UpdatedAt = DateTime.UtcNow;
                        hasChanges = true;
                    }
                }

                if (hasChanges)
                {
                    await _context.SaveChangesAsync();
                }
            }
        }
        catch { /* Non-blocking auto-sync */ }

        var q = _context.ProviderNominations.AsNoTracking().Where(n => !n.IsDeleted);

        if (!string.IsNullOrWhiteSpace(status))
        {
            q = q.Where(n => n.Status == status);
        }

        if (!string.IsNullOrWhiteSpace(query))
        {
            var search = query.Trim().ToLower();
            q = q.Where(n =>
                n.ProviderName.ToLower().Contains(search) ||
                n.PhoneNumber.ToLower().Contains(search) ||
                n.Profession.ToLower().Contains(search) ||
                (n.City != null && n.City.ToLower().Contains(search)) ||
                (n.NominatedByName != null && n.NominatedByName.ToLower().Contains(search)));
        }

        var total = await q.CountAsync();
        var items = await q.OrderByDescending(n => n.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(n => new ProviderNominationDto
            {
                Id = n.Id,
                ProviderName = n.ProviderName,
                PhoneNumber = n.PhoneNumber,
                Profession = n.Profession,
                City = n.City,
                Notes = n.Notes,
                NominatedByUserId = n.NominatedByUserId,
                NominatedByName = n.NominatedByName,
                NominatedByPhone = n.NominatedByPhone,
                Status = n.Status,
                AdminNotes = n.AdminNotes,
                ContactedAt = n.ContactedAt,
                CreatedAt = n.CreatedAt
            })
            .ToListAsync();

        // Summary counts
        var newCount = await _context.ProviderNominations.CountAsync(n => !n.IsDeleted && n.Status == "جديد");
        var contactedCount = await _context.ProviderNominations.CountAsync(n => !n.IsDeleted && n.Status == "تم التواصل");
        var joinedCount = await _context.ProviderNominations.CountAsync(n => !n.IsDeleted && n.Status == "تم الانضمام");
        var totalCount = await _context.ProviderNominations.CountAsync(n => !n.IsDeleted);

        return Ok(new
        {
            success = true,
            total,
            items,
            stats = new
            {
                total = totalCount,
                newCount,
                contactedCount,
                joinedCount
            }
        });
    }

    /// <summary>
    /// Admin: Update nomination details (name, phone, profession, city, notes, referrer, etc.).
    /// </summary>
    [HttpPut("{id}")]
    [Authorize(Roles = "Admin,SystemAdmin,SuperAdmin")]
    public async Task<IActionResult> Update(int id, [FromBody] UpdateProviderNominationRequest request)
    {
        var item = await _context.ProviderNominations.FirstOrDefaultAsync(n => n.Id == id && !n.IsDeleted);
        if (item == null)
        {
            return NotFound(new { success = false, message = "طلب الترشيح غير موجود" });
        }

        if (string.IsNullOrWhiteSpace(request.ProviderName) || string.IsNullOrWhiteSpace(request.PhoneNumber))
        {
            return BadRequest(new { success = false, message = "يرجى كتابة اسم مقدم الخدمة ورقم الهاتف" });
        }

        item.ProviderName = request.ProviderName.Trim();
        item.PhoneNumber = request.PhoneNumber.Trim();
        if (!string.IsNullOrWhiteSpace(request.Profession))
        {
            item.Profession = request.Profession.Trim();
        }
        item.City = request.City?.Trim();
        item.Notes = request.Notes?.Trim();
        if (!string.IsNullOrWhiteSpace(request.NominatedByName))
        {
            item.NominatedByName = request.NominatedByName.Trim();
        }
        if (!string.IsNullOrWhiteSpace(request.NominatedByPhone))
        {
            item.NominatedByPhone = request.NominatedByPhone.Trim();
        }
        if (!string.IsNullOrWhiteSpace(request.Status))
        {
            item.Status = request.Status.Trim();
            if (item.Status == "تم التواصل" && item.ContactedAt == null)
            {
                item.ContactedAt = DateTime.UtcNow;
            }
        }
        if (request.AdminNotes != null)
        {
            item.AdminNotes = request.AdminNotes.Trim();
        }

        item.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        return Ok(new { success = true, message = "تم تعديل بيانات الترشيح بنجاح" });
    }

    /// <summary>
    /// Admin: Update nomination status and admin notes.
    /// </summary>
    [HttpPut("{id}/status")]
    [Authorize(Roles = "Admin,SystemAdmin,SuperAdmin")]
    public async Task<IActionResult> UpdateStatus(int id, [FromBody] UpdateNominationStatusRequest request)
    {
        var item = await _context.ProviderNominations.FirstOrDefaultAsync(n => n.Id == id && !n.IsDeleted);
        if (item == null)
        {
            return NotFound(new { success = false, message = "طلب الترشيح غير موجود" });
        }

        if (!string.IsNullOrWhiteSpace(request.Status))
        {
            item.Status = request.Status.Trim();
            if (item.Status == "تم التواصل" && item.ContactedAt == null)
            {
                item.ContactedAt = DateTime.UtcNow;
            }
        }

        if (request.AdminNotes != null)
        {
            item.AdminNotes = request.AdminNotes.Trim();
        }

        item.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        return Ok(new { success = true, message = "تم تحديث حالة الترشيح بنجاح" });
    }

    /// <summary>
    /// Admin: Soft delete nomination.
    /// </summary>
    [HttpDelete("{id}")]
    [Authorize(Roles = "Admin,SystemAdmin,SuperAdmin")]
    public async Task<IActionResult> Delete(int id)
    {
        var item = await _context.ProviderNominations.FirstOrDefaultAsync(n => n.Id == id);
        if (item == null)
        {
            return NotFound(new { success = false, message = "طلب الترشيح غير موجود" });
        }

        item.IsDeleted = true;
        item.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        return Ok(new { success = true, message = "تم حذف الترشيح" });
    }
}
