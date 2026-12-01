using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using Khadamat.Application.Interfaces;
using Khadamat.Domain.Entities;
using Khadamat.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Khadamat.Infrastructure.Services;

public class ServiceCardService : IServiceCardService
{
    private readonly KhadamatDbContext _context;
    private readonly IImageStorageService _imageStorage;
    private readonly IWebHostEnvironment _env;
    private readonly IConfiguration _configuration;
    private readonly ILogger<ServiceCardService> _logger;

    public ServiceCardService(
        KhadamatDbContext context,
        IImageStorageService imageStorage,
        IWebHostEnvironment env,
        IConfiguration configuration,
        ILogger<ServiceCardService> logger)
    {
        _context = context;
        _imageStorage = imageStorage;
        _env = env;
        _configuration = configuration;
        _logger = logger;
    }

    public async Task<string?> GenerateCardAsync(int serviceId, bool force = false, CancellationToken ct = default)
    {
        try
        {
            var webRoot = _env.WebRootPath ?? Path.Combine(_env.ContentRootPath, "wwwroot");
            var cardStoragePath = _imageStorage.GetFilePath("share_cards", $"card_{serviceId}.png");
            var fallbackCardPath = Path.Combine(webRoot, "images", "share_cards", $"card_{serviceId}.png");

            // 1. If not forcing and a valid card already exists (> 20KB), return it
            if (!force)
            {
                string? existingPath = File.Exists(cardStoragePath) ? cardStoragePath : (File.Exists(fallbackCardPath) ? fallbackCardPath : null);
                if (existingPath != null)
                {
                    var fileInfo = new FileInfo(existingPath);
                    if (fileInfo.Length > 20000)
                    {
                        var ts = fileInfo.LastWriteTimeUtc.Ticks;
                        return $"images/share_cards/card_{serviceId}.png?v={ts}";
                    }
                }
            }

            // 2. Fetch service with all necessary relations
            var service = await _context.Services
                .Include(s => s.Category)
                .Include(s => s.SubCategory)
                .Include(s => s.City).ThenInclude(c => c!.Governorate)
                .Include(s => s.ProviderProfile)
                .Include(s => s.Images)
                .FirstOrDefaultAsync(s => s.Id == serviceId, ct);

            if (service == null)
            {
                _logger.LogWarning("[ServiceCardService] Service {ServiceId} not found", serviceId);
                return null;
            }

            // 3. Resolve logo and source service photo
            var logoCandidate = Path.Combine(webRoot, "images", "logo.png");
            string? sourceFile = null;

            var firstImg = service.ImageUrl ?? service.Images?.FirstOrDefault()?.ImageUrl;
            if (!string.IsNullOrEmpty(firstImg) && !firstImg.Contains("/gen/") && !firstImg.Contains("/placeholders/"))
            {
                var cleanName = firstImg.TrimStart('/').Replace("images/services/", "").Replace("images/", "");
                var testPath = _imageStorage.GetFilePath("services", cleanName);
                if (File.Exists(testPath)) sourceFile = testPath;
                else
                {
                    var fallback = Path.Combine(webRoot, "images", "services", cleanName);
                    if (File.Exists(fallback)) sourceFile = fallback;
                }
            }

            if (sourceFile == null && !string.IsNullOrEmpty(service.SubCategory?.ImageUrl))
            {
                var cleanName = service.SubCategory.ImageUrl.TrimStart('/').Replace("images/subcategories/", "");
                var testPath = _imageStorage.GetFilePath("subcategories", cleanName);
                if (File.Exists(testPath)) sourceFile = testPath;
                else
                {
                    var fallback = Path.Combine(webRoot, "images", "subcategories", cleanName);
                    if (File.Exists(fallback)) sourceFile = fallback;
                }
            }

            if (sourceFile == null && !string.IsNullOrEmpty(service.Category?.ImageUrl))
            {
                var cleanName = service.Category.ImageUrl.TrimStart('/').Replace("images/categories/", "");
                var testPath = _imageStorage.GetFilePath("categories", cleanName);
                if (File.Exists(testPath)) sourceFile = testPath;
                else
                {
                    var fallback = Path.Combine(webRoot, "images", "categories", cleanName);
                    if (File.Exists(fallback)) sourceFile = fallback;
                }
            }

            if (sourceFile == null && File.Exists(logoCandidate))
            {
                sourceFile = logoCandidate;
            }

            // 4. Construct service sharing URL
            var baseUrl = _configuration["ApiSettings:WebAppBaseUrl"]?.TrimEnd('/') ?? "https://khadamawy.eis-dev.com";
            var serviceUrl = $"{baseUrl}/share/service/{service.Id}";

            // 5. Invalidate old cached files before writing new one
            await InvalidateCardAsync(serviceId, ct);

            // 6. Draw card using ServiceCardDrawer (Windows native drawing with Arabic typography & QR)
            byte[] cardPngBytes = Array.Empty<byte>();
            if (OperatingSystem.IsWindows())
            {
                try
                {
                    cardPngBytes = await ServiceCardDrawer.GenerateCardPngBytesAsync(
                        service,
                        serviceUrl,
                        sourceFile,
                        File.Exists(logoCandidate) ? logoCandidate : null
                    );
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "[ServiceCardService] ServiceCardDrawer failed for service {ServiceId}: {Message}", serviceId, ex.Message);
                }
            }

            // Fallback if drawing failed or returned empty
            if (cardPngBytes == null || cardPngBytes.Length < 5000)
            {
                if (!string.IsNullOrEmpty(sourceFile) && File.Exists(sourceFile) && sourceFile != logoCandidate)
                {
                    try { cardPngBytes = await File.ReadAllBytesAsync(sourceFile, ct); } catch { }
                }
                else if (File.Exists(logoCandidate))
                {
                    try { cardPngBytes = await File.ReadAllBytesAsync(logoCandidate, ct); } catch { }
                }
            }

            if (cardPngBytes == null || cardPngBytes.Length == 0)
            {
                _logger.LogWarning("[ServiceCardService] Unable to generate bytes for service {ServiceId}", serviceId);
                return null;
            }

            // 7. Save to storage
            var dir = Path.GetDirectoryName(cardStoragePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            await File.WriteAllBytesAsync(cardStoragePath, cardPngBytes, ct);

            // Also keep wwwroot copy in sync if external storage is active
            if (_imageStorage.IsExternalStorageConfigured)
            {
                try
                {
                    var fbDir = Path.GetDirectoryName(fallbackCardPath);
                    if (!string.IsNullOrEmpty(fbDir) && !Directory.Exists(fbDir))
                    {
                        Directory.CreateDirectory(fbDir);
                    }
                    await File.WriteAllBytesAsync(fallbackCardPath, cardPngBytes, ct);
                }
                catch { }
            }

            var timestamp = DateTime.UtcNow.Ticks;
            _logger.LogInformation("[ServiceCardService] Successfully generated card for service {ServiceId} ({Bytes} bytes)", serviceId, cardPngBytes.Length);
            return $"images/share_cards/card_{serviceId}.png?v={timestamp}";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[ServiceCardService] Error in GenerateCardAsync for service {ServiceId}: {Message}", serviceId, ex.Message);
            return null;
        }
    }

    public Task<bool> InvalidateCardAsync(int serviceId, CancellationToken ct = default)
    {
        try
        {
            var webRoot = _env.WebRootPath ?? Path.Combine(_env.ContentRootPath, "wwwroot");

            // 1. Storage files
            _imageStorage.DeleteFile("share_cards", $"card_{serviceId}.png");
            _imageStorage.DeleteFile("share_cards", $"og_contained_{serviceId}.jpg");

            // 2. Direct fallback files
            var fallbackCard = Path.Combine(webRoot, "images", "share_cards", $"card_{serviceId}.png");
            if (File.Exists(fallbackCard))
            {
                try { File.Delete(fallbackCard); } catch { }
            }

            var fallbackOg = Path.Combine(webRoot, "images", "share_cards", $"og_contained_{serviceId}.jpg");
            if (File.Exists(fallbackOg))
            {
                try { File.Delete(fallbackOg); } catch { }
            }

            _logger.LogInformation("[ServiceCardService] Invalidated share card cache for service {ServiceId}", serviceId);
            return Task.FromResult(true);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[ServiceCardService] Failed to invalidate card for service {ServiceId}: {Message}", serviceId, ex.Message);
            return Task.FromResult(false);
        }
    }

    public async Task<BatchCardRegenResultDto> BatchRegenerateCardsAsync(int maxCount = 50, bool onlyStale = false, CancellationToken ct = default)
    {
        var result = new BatchCardRegenResultDto();
        try
        {
            var webRoot = _env.WebRootPath ?? Path.Combine(_env.ContentRootPath, "wwwroot");

            var query = _context.Services
                .AsNoTracking()
                .Where(s => !s.IsDeleted);

            var servicesList = await query
                .OrderByDescending(s => s.UpdatedAt ?? s.CreatedAt)
                .Take(maxCount)
                .Select(s => new { s.Id, s.Name, s.UpdatedAt, s.CreatedAt })
                .ToListAsync(ct);

            foreach (var s in servicesList)
            {
                if (ct.IsCancellationRequested) break;

                bool shouldRegen = true;
                if (onlyStale)
                {
                    var cardStoragePath = _imageStorage.GetFilePath("share_cards", $"card_{s.Id}.png");
                    var fallbackCardPath = Path.Combine(webRoot, "images", "share_cards", $"card_{s.Id}.png");
                    string? existing = File.Exists(cardStoragePath) ? cardStoragePath : (File.Exists(fallbackCardPath) ? fallbackCardPath : null);

                    if (existing != null)
                    {
                        var fileDate = File.GetLastWriteTimeUtc(existing);
                        var serviceDate = s.UpdatedAt ?? s.CreatedAt;
                        if (fileDate >= serviceDate && new FileInfo(existing).Length > 20000)
                        {
                            shouldRegen = false; // card is newer than service update
                        }
                    }
                }

                if (shouldRegen)
                {
                    result.ProcessedCount++;
                    var url = await GenerateCardAsync(s.Id, force: true, ct);
                    if (!string.IsNullOrEmpty(url))
                    {
                        result.SuccessCount++;
                    }
                    else
                    {
                        result.FailedCount++;
                        result.Messages.Add($"خدمة #{s.Id} ({s.Name}): تعذر توليد الكارت");
                    }
                }
            }

            result.Messages.Insert(0, $"تمت معالجة {result.ProcessedCount} خدمة: نجح {result.SuccessCount} وفشل {result.FailedCount}.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[ServiceCardService] Error in BatchRegenerateCardsAsync: {Message}", ex.Message);
            result.Messages.Add($"خطأ أثناء التحديث الدفعي: {ex.Message}");
        }

        return result;
    }
}
