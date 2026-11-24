using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Khadamat.Application.DTOs;
using Khadamat.Application.Interfaces;
using Khadamat.Domain.Entities;
using Khadamat.Infrastructure.Identity;
using Khadamat.Infrastructure.Persistence;

namespace Khadamat.Infrastructure.Services;

public class TesterTrackingService : ITesterTrackingService
{
    private readonly KhadamatDbContext _context;
    private readonly UserManager<ApplicationUser> _userManager;

    public TesterTrackingService(KhadamatDbContext context, UserManager<ApplicationUser> userManager)
    {
        _context = context;
        _userManager = userManager;
    }

    private static DateTime GetCairoToday()
    {
        try
        {
            var tz = TimeZoneInfo.FindSystemTimeZoneById("Egypt Standard Time");
            return TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, tz).Date;
        }
        catch
        {
            return DateTime.UtcNow.AddHours(2).Date;
        }
    }

    public Task<bool> IsTrackingEnabledAsync()
    {
        // Testing phase concluded. Permanently disabled.
        return Task.FromResult(false);
    }

    public async Task<bool> SetTrackingEnabledAsync(bool enabled)
    {
        var settings = await _context.AppSettings.FirstOrDefaultAsync();
        if (settings == null)
        {
            settings = new AppSettings { EnableTesterTracking = enabled };
            _context.AppSettings.Add(settings);
        }
        else
        {
            settings.EnableTesterTracking = enabled;
            settings.UpdatedAt = DateTime.UtcNow;
        }

        await _context.SaveChangesAsync();
        return true;
    }

    public Task<TesterDeviceDto> RecordPingAsync(TesterPingRequest request, string? currentUserId, string? clientIp)
    {
        // Testing phase concluded. No pings recorded.
        return Task.FromResult(new TesterDeviceDto
        {
            DeviceIdentifier = request.DeviceIdentifier ?? string.Empty,
            IsTrackingEnabled = false
        });
    }

    public async Task<bool> IdentifyTesterAsync(TesterIdentifyRequest request, string? currentUserId)
    {
        var isEnabled = await IsTrackingEnabledAsync();
        if (!isEnabled)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(request.DeviceIdentifier)) return false;

        // Google Play closed testing strictly requires a Gmail account (@gmail.com / @googlemail.com)
        if (string.IsNullOrWhiteSpace(request.TesterEmail) ||
            (!request.TesterEmail.Trim().EndsWith("@gmail.com", StringComparison.OrdinalIgnoreCase) &&
             !request.TesterEmail.Trim().EndsWith("@googlemail.com", StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        var device = await _context.TesterDevices
            .FirstOrDefaultAsync(d => d.DeviceIdentifier == request.DeviceIdentifier);

        if (device == null)
        {
            var cairoToday = GetCairoToday();
            device = new TesterDevice
            {
                DeviceIdentifier = request.DeviceIdentifier,
                TesterEmail = request.TesterEmail,
                TesterName = request.TesterName,
                PhoneNumber = request.PhoneNumber,
                UserId = currentUserId,
                FirstSeenAt = DateTime.UtcNow,
                LastSeenAt = DateTime.UtcNow,
                LastStreakDate = cairoToday,
                ConsecutiveDaysStreak = 1,
                TotalActiveDays = 1
            };
            _context.TesterDevices.Add(device);
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(request.TesterEmail)) device.TesterEmail = request.TesterEmail.Trim();
            if (!string.IsNullOrWhiteSpace(request.TesterName)) device.TesterName = request.TesterName.Trim();
            if (!string.IsNullOrWhiteSpace(request.PhoneNumber)) device.PhoneNumber = request.PhoneNumber.Trim();
            if (!string.IsNullOrWhiteSpace(currentUserId)) device.UserId = currentUserId;
        }

        await _context.SaveChangesAsync();
        return true;
    }

    public async Task<TestersDashboardSummaryDto> GetDashboardAsync()
    {
        var cairoToday = GetCairoToday();
        var isEnabled = await IsTrackingEnabledAsync();

        var devices = await _context.TesterDevices
            .Where(d => !d.IsDeleted &&
                        (d.OperatingSystem == null || !d.OperatingSystem.Contains("Windows")) &&
                        (d.DeviceModel == null || !d.DeviceModel.Contains("PC")) &&
                        d.TesterEmail != null &&
                        (d.TesterEmail.EndsWith("@gmail.com") || d.TesterEmail.EndsWith("@googlemail.com")))
            .OrderByDescending(d => d.LastSeenAt)
            .ToListAsync();

        var dtoList = devices.Select(d => MapToDto(d, cairoToday, isEnabled)).ToList();

        var summary = new TestersDashboardSummaryDto
        {
            IsTrackingEnabled = isEnabled,
            TotalTesters = dtoList.Count,
            ActiveTodayCount = dtoList.Count(d => d.IsOpenToday),
            InactiveTodayCount = dtoList.Count(d => !d.IsOpenToday),
            CompletedTestersCount = dtoList.Count(d => d.IsCompleted),
            StreakBrokenCount = dtoList.Count(d => d.HasMissedStreak),
            Testers = dtoList
        };

        return summary;
    }

    public async Task<bool> AssignTesterAsync(int id, AssignTesterRequest request)
    {
        var device = await _context.TesterDevices.FindAsync(id);
        if (device == null) return false;

        if (!string.IsNullOrWhiteSpace(request.TesterEmail) &&
            !request.TesterEmail.Trim().EndsWith("@gmail.com", StringComparison.OrdinalIgnoreCase) &&
            !request.TesterEmail.Trim().EndsWith("@googlemail.com", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (request.TesterName != null) device.TesterName = request.TesterName.Trim();
        if (request.TesterEmail != null) device.TesterEmail = request.TesterEmail.Trim();
        if (request.PhoneNumber != null) device.PhoneNumber = request.PhoneNumber.Trim();
        if (request.Notes != null) device.Notes = request.Notes.Trim();

        await _context.SaveChangesAsync();
        return true;
    }

    public async Task<List<TesterActivityLogDto>> GetDeviceLogsAsync(int id)
    {
        return await _context.TesterActivityLogs
            .Where(l => l.TesterDeviceId == id)
            .OrderByDescending(l => l.OpenedAt)
            .Take(100)
            .Select(l => new TesterActivityLogDto
            {
                Id = l.Id,
                OpenedAt = l.OpenedAt,
                VisitDate = l.VisitDate,
                IpAddress = l.IpAddress,
                DeviceModel = l.DeviceModel,
                OperatingSystem = l.OperatingSystem,
                IsNativeApp = l.IsNativeApp
            })
            .ToListAsync();
    }

    public async Task<bool> DeleteTesterDeviceAsync(int id)
    {
        var device = await _context.TesterDevices.FindAsync(id);
        if (device == null) return false;

        device.IsDeleted = true;
        device.DeletedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();
        return true;
    }

    private static TesterDeviceDto MapToDto(TesterDevice d, DateTime cairoToday, bool isTrackingEnabled = true)
    {
        var isOpenToday = d.LastStreakDate.HasValue && d.LastStreakDate.Value.Date == cairoToday;

        return new TesterDeviceDto
        {
            Id = d.Id,
            DeviceIdentifier = d.DeviceIdentifier,
            UserId = d.UserId,
            TesterEmail = d.TesterEmail,
            TesterName = d.TesterName,
            PhoneNumber = d.PhoneNumber,
            DeviceModel = d.DeviceModel,
            OperatingSystem = d.OperatingSystem,
            IpAddress = d.IpAddress,
            FirstSeenAt = d.FirstSeenAt,
            LastSeenAt = d.LastSeenAt,
            LastStreakDate = d.LastStreakDate,
            ConsecutiveDaysStreak = d.ConsecutiveDaysStreak,
            TotalActiveDays = d.TotalActiveDays,
            TargetDays = d.TargetDays,
            HasMissedStreak = d.HasMissedStreak,
            Notes = d.Notes,
            IsOpenToday = isOpenToday,
            IsTrackingEnabled = isTrackingEnabled
        };
    }
}
