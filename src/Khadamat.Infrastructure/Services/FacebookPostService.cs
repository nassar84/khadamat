using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Khadamat.Application.Interfaces;
using Khadamat.Domain.Entities;
using Khadamat.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace Khadamat.Infrastructure.Services;

public class FacebookPostService : IFacebookPostService
{
    private readonly KhadamatDbContext _context;
    private readonly HttpClient _httpClient;
    private readonly IImageStorageService _imageStorage;
    private readonly IWebHostEnvironment _env;
    private readonly IConfiguration _configuration;
    private readonly ILogger<FacebookPostService> _logger;

    public FacebookPostService(
        KhadamatDbContext context,
        HttpClient httpClient,
        IImageStorageService imageStorage,
        IWebHostEnvironment env,
        IConfiguration configuration,
        ILogger<FacebookPostService> logger)
    {
        _context = context;
        _httpClient = httpClient;
        _imageStorage = imageStorage;
        _env = env;
        _configuration = configuration;
        _logger = logger;
    }

    public async Task<FacebookPostResult> PostServiceWelcomeAsync(int serviceId, CancellationToken cancellationToken = default)
    {
        try
        {
            // 1. Get Facebook credentials
            var (pageId, accessToken, isEnabled) = await GetFacebookConfigAsync();
            if (!isEnabled)
            {
                _logger.LogInformation("[FacebookPost] Auto-post is disabled in settings. Skipping service {ServiceId}", serviceId);
                return FacebookPostResult.Failed("النشر التلقائي على فيسبوك معطل في إعدادات النظام.");
            }

            if (string.IsNullOrWhiteSpace(pageId) || string.IsNullOrWhiteSpace(accessToken))
            {
                _logger.LogWarning("[FacebookPost] Facebook Page ID or Access Token is missing in settings. Skipping service {ServiceId}", serviceId);
                return FacebookPostResult.Failed("معرّف صفحة فيسبوك أو توكن الوصول غير محدد في إعدادات النظام.");
            }

            // 2. Fetch service data with navigation properties
            var service = await _context.Services
                .Include(s => s.Category)
                .Include(s => s.SubCategory)
                .Include(s => s.City)
                    .ThenInclude(c => c!.Governorate)
                .Include(s => s.ProviderProfile)
                .Include(s => s.Images)
                .FirstOrDefaultAsync(s => s.Id == serviceId, cancellationToken);

            if (service == null)
            {
                return FacebookPostResult.Failed($"الخدمة رقم {serviceId} غير موجودة.");
            }

            // 3. Prepare Base URLs & links
            var baseUrl = GetBaseUrl();
            var serviceUrl = $"{baseUrl}/share/service/{service.Id}";
            var appStoreUrl = "https://play.google.com/store/apps/details?id=com.nassar84.khadamawy";

            var settings = await _context.AppSettings.FirstOrDefaultAsync(cancellationToken);
            if (!string.IsNullOrEmpty(settings?.GooglePlayUrl))
            {
                appStoreUrl = settings.GooglePlayUrl;
            }

            // 4. Build post caption text
            var caption = BuildWelcomePostCaption(service, serviceUrl, appStoreUrl);

            // 5. Ensure service card image exists on disk or generate it
            var cardBytes = await EnsureServiceCardImageBytesAsync(service, serviceUrl);

            // 6. Post to Facebook Meta Graph API
            return await PublishPhotoToPageAsync(pageId, accessToken, caption, cardBytes, $"card_{service.Id}.png", cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[FacebookPost] Error posting welcome for service {ServiceId}: {Message}", serviceId, ex.Message);
            return FacebookPostResult.Failed($"حدث استثناء أثناء النشر: {ex.Message}");
        }
    }

    public async Task<FacebookPostResult> TestPostAsync(string message, CancellationToken cancellationToken = default)
    {
        try
        {
            var (pageId, accessToken, _) = await GetFacebookConfigAsync();
            if (string.IsNullOrWhiteSpace(pageId) || string.IsNullOrWhiteSpace(accessToken))
            {
                return FacebookPostResult.Failed("معرّف صفحة فيسبوك أو توكن الوصول غير محدد في الإعدادات.");
            }

            var webRoot = _env.WebRootPath ?? Path.Combine(_env.ContentRootPath, "wwwroot");
            var logoPath = Path.Combine(webRoot, "images", "logo.png");

            byte[]? imageBytes = null;
            string fileName = "logo.png";
            if (File.Exists(logoPath))
            {
                imageBytes = await File.ReadAllBytesAsync(logoPath, cancellationToken);
            }

            var postCaption = !string.IsNullOrWhiteSpace(message)
                ? message
                : $"🚀 اختبار النشر التلقائي من لوحة تحكم منصة وتطبيق خدماوي بنجاح! ✅\nالتاريخ والتوقيت: {DateTime.Now:yyyy-MM-dd HH:mm:ss}\nرابط المنصة: https://khadamawy.eis-dev.com";

            if (imageBytes != null && imageBytes.Length > 0)
            {
                return await PublishPhotoToPageAsync(pageId, accessToken, postCaption, imageBytes, fileName, cancellationToken);
            }
            else
            {
                return await PublishTextToPageFeedAsync(pageId, accessToken, postCaption, cancellationToken);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[FacebookPost] Test post failed: {Message}", ex.Message);
            return FacebookPostResult.Failed($"فشل اختبار النشر: {ex.Message}");
        }
    }

    private async Task<(string PageId, string AccessToken, bool IsEnabled)> GetFacebookConfigAsync()
    {
        var settings = await _context.AppSettings.FirstOrDefaultAsync();
        
        var pageId = settings?.FacebookPageId?.Trim();
        if (string.IsNullOrEmpty(pageId))
        {
            pageId = _configuration["Facebook:PageId"]?.Trim();
        }

        var accessToken = settings?.FacebookPageAccessToken?.Trim();
        if (string.IsNullOrEmpty(accessToken))
        {
            accessToken = _configuration["Facebook:PageAccessToken"]?.Trim();
        }

        bool isEnabled = settings?.FacebookAutoPostEnabled ?? true;
        if (bool.TryParse(_configuration["Facebook:AutoPostEnabled"], out var cfgEnabled))
        {
            isEnabled = isEnabled && cfgEnabled;
        }

        return (pageId ?? string.Empty, accessToken ?? string.Empty, isEnabled);
    }

    private string GetBaseUrl()
    {
        var configUrl = _configuration["ApiSettings:WebAppBaseUrl"];
        if (!string.IsNullOrEmpty(configUrl) && !configUrl.Contains("localhost"))
        {
            return configUrl.TrimEnd('/');
        }

        var allowedOrigins = _configuration.GetSection("Cors:AllowedOrigins").Get<string[]>();
        var publicOrigin = allowedOrigins?.FirstOrDefault(o => o.StartsWith("https://") && !o.Contains("localhost"));
        return !string.IsNullOrEmpty(publicOrigin) ? publicOrigin.TrimEnd('/') : "https://khadamawy.eis-dev.com";
    }

    private string BuildWelcomePostCaption(Service service, string serviceUrl, string appStoreUrl)
    {
        var categoryName = service.SubCategory?.Name ?? service.Category?.Name ?? "خدمات عامة";

        var sb = new System.Text.StringBuilder();
        sb.AppendLine("🎉 عيلة «مجتمع خدماوي» بتكبر بيكم ومعاكم كل يوم! 🚀✨");
        sb.AppendLine("يا أهلاً وسهلاً.. رحبوا معانا بأحدث خدمة انضمت للمنصة والتطبيق: 👏🌟");
        sb.AppendLine();
        sb.AppendLine($"⭐ اسم الخدمة: {service.Name}");
        sb.AppendLine($"🗂️ نوع الخدمة / التصنيف: {categoryName}");
        sb.AppendLine();
        sb.AppendLine("📌 كل تفاصيل الخدمة وأرقام التواصل ومواعيد العمل والأسعار موضحة بكارت الخدمة المرفق بالمنشور! 👆🎨");
        sb.AppendLine();
        sb.AppendLine("🔗 رابط تفاصيل الخدمة والاتصال المباشر على المنصة:");
        sb.AppendLine(serviceUrl);
        sb.AppendLine();
        sb.AppendLine("📲 حمّل تطبيق خدماوي الآن مجاناً من Google Play:");
        sb.AppendLine(appStoreUrl);
        sb.AppendLine();

        // Hashtags
        var city = service.City?.City_Name_AR ?? "";
        var cityTag = !string.IsNullOrWhiteSpace(city) ? $"#{city.Replace(" ", "_")}" : "";
        var catTag = !string.IsNullOrWhiteSpace(categoryName) ? $"#{categoryName.Replace(" ", "_").Replace("-", "_")}" : "";
        sb.AppendLine($"#مجتمع_خدماوي #خدماوي #سوق_الخدمات {cityTag} {catTag}".Trim());

        return sb.ToString();
    }

    private async Task<byte[]> EnsureServiceCardImageBytesAsync(Service service, string serviceUrl)
    {
        var webRoot = _env.WebRootPath ?? Path.Combine(_env.ContentRootPath, "wwwroot");
        var logoCandidate = Path.Combine(webRoot, "images", "logo.png");
        long logoSize = File.Exists(logoCandidate) ? new FileInfo(logoCandidate).Length : -1;

        // 1. Check if client-rendered card already exists on disk and is a REAL card (not an old logo fallback)
        var cardPath = _imageStorage.GetFilePath("share_cards", $"card_{service.Id}.png");
        var fallbackCardPath = Path.Combine(webRoot, "images", "share_cards", $"card_{service.Id}.png");

        string? existingPath = File.Exists(cardPath) ? cardPath : (File.Exists(fallbackCardPath) ? fallbackCardPath : null);
        if (existingPath != null)
        {
            try
            {
                var existingInfo = new FileInfo(existingPath);
                // If the cached file matches the exact size of the logo.png fallback or is corrupted/empty, discard it
                if (logoSize > 0 && existingInfo.Length == logoSize)
                {
                    _logger.LogInformation("[FacebookPost] Stale logo card detected for service {ServiceId} ({Path}). Deleting to regenerate real card.", service.Id, existingPath);
                    try { File.Delete(existingPath); } catch { }
                }
                else if (existingInfo.Length > 20000)
                {
                    return await File.ReadAllBytesAsync(existingPath);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[FacebookPost] Could not check existing card file: {Message}", ex.Message);
            }
        }

        // 2. Find best source image for the service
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

        // 3. Generate high-quality branded 1200x630 service card with Arabic typography & QR Code
        byte[] cardPngBytes = Array.Empty<byte>();
        bool isRealCard = false;

        try
        {
            cardPngBytes = await ServiceCardDrawer.GenerateCardPngBytesAsync(
                service,
                serviceUrl,
                sourceFile,
                File.Exists(logoCandidate) ? logoCandidate : null
            );
            if (cardPngBytes != null && cardPngBytes.Length > 5000)
            {
                isRealCard = true;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[FacebookPost] Error drawing service card via ServiceCardDrawer: {Message}", ex.Message);
        }

        // Fallback: If drawing fails, use service photo first before logo
        if (!isRealCard || cardPngBytes.Length == 0)
        {
            if (!string.IsNullOrEmpty(sourceFile) && File.Exists(sourceFile) && sourceFile != logoCandidate)
            {
                try
                {
                    cardPngBytes = await File.ReadAllBytesAsync(sourceFile);
                    _logger.LogInformation("[FacebookPost] Fallback: using service photo {SourceFile} for service {ServiceId}", sourceFile, service.Id);
                }
                catch { }
            }

            if (cardPngBytes.Length == 0 && File.Exists(logoCandidate))
            {
                cardPngBytes = await File.ReadAllBytesAsync(logoCandidate);
                _logger.LogWarning("[FacebookPost] Ultimate fallback: using logo for service {ServiceId}", service.Id);
            }
        }

        // 4. Save generated card to disk ONLY if it is a real generated card (NEVER cache logo as service card!)
        if (isRealCard && cardPngBytes.Length > 0)
        {
            try
            {
                var dir = Path.GetDirectoryName(cardPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                await File.WriteAllBytesAsync(cardPath, cardPngBytes);

                var fallbackDir = Path.GetDirectoryName(fallbackCardPath);
                if (!string.IsNullOrEmpty(fallbackDir) && !Directory.Exists(fallbackDir))
                {
                    Directory.CreateDirectory(fallbackDir);
                }
                await File.WriteAllBytesAsync(fallbackCardPath, cardPngBytes);
            }
            catch (Exception ex)
            {
                _logger.LogWarning("[FacebookPost] Could not save generated card image to disk: {Message}", ex.Message);
            }
        }

        return cardPngBytes;
    }

    private async Task<FacebookPostResult> PublishPhotoToPageAsync(
        string pageId,
        string accessToken,
        string caption,
        byte[] imageBytes,
        string fileName,
        CancellationToken cancellationToken)
    {
        var url = $"https://graph.facebook.com/v19.0/{pageId}/photos";

        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(accessToken), "access_token");
        form.Add(new StringContent(caption), "caption");

        var imageContent = new ByteArrayContent(imageBytes);
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        var mime = ext == ".jpg" || ext == ".jpeg" ? "image/jpeg" : "image/png";
        imageContent.Headers.ContentType = new MediaTypeHeaderValue(mime);
        form.Add(imageContent, "source", fileName);

        _logger.LogInformation("[FacebookPost] Sending photo post to Facebook Page {PageId} (Image size: {Size} bytes)", pageId, imageBytes.Length);

        var response = await _httpClient.PostAsync(url, form, cancellationToken);
        var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);

        if (response.IsSuccessStatusCode)
        {
            try
            {
                using var doc = JsonDocument.Parse(responseBody);
                var root = doc.RootElement;
                var photoId = root.TryGetProperty("id", out var idProp) ? idProp.GetString() : null;
                var postId = root.TryGetProperty("post_id", out var pProp) ? pProp.GetString() : photoId;

                _logger.LogInformation("[FacebookPost] Successfully published photo post {PostId} on Page {PageId}", postId, pageId);
                return FacebookPostResult.Succeeded(postId ?? "success", photoId);
            }
            catch
            {
                return FacebookPostResult.Succeeded("success");
            }
        }
        else
        {
            string errorMsg = responseBody;
            try
            {
                using var doc = JsonDocument.Parse(responseBody);
                if (doc.RootElement.TryGetProperty("error", out var errObj) &&
                    errObj.TryGetProperty("message", out var msgProp))
                {
                    errorMsg = msgProp.GetString() ?? responseBody;
                }
            }
            catch { }

            _logger.LogError("[FacebookPost] Graph API returned error (HTTP {Status}): {Error}", (int)response.StatusCode, errorMsg);
            return FacebookPostResult.Failed($"خطأ فيسبوك ({response.StatusCode}): {errorMsg}");
        }
    }

    private async Task<FacebookPostResult> PublishTextToPageFeedAsync(
        string pageId,
        string accessToken,
        string message,
        CancellationToken cancellationToken)
    {
        var url = $"https://graph.facebook.com/v19.0/{pageId}/feed";

        var form = new System.Collections.Generic.Dictionary<string, string>
        {
            ["access_token"] = accessToken,
            ["message"] = message
        };

        var response = await _httpClient.PostAsync(url, new FormUrlEncodedContent(form), cancellationToken);
        var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);

        if (response.IsSuccessStatusCode)
        {
            try
            {
                using var doc = JsonDocument.Parse(responseBody);
                var id = doc.RootElement.GetProperty("id").GetString();
                return FacebookPostResult.Succeeded(id ?? "success");
            }
            catch
            {
                return FacebookPostResult.Succeeded("success");
            }
        }
        else
        {
            string errorMsg = responseBody;
            try
            {
                using var doc = JsonDocument.Parse(responseBody);
                if (doc.RootElement.TryGetProperty("error", out var errObj) &&
                    errObj.TryGetProperty("message", out var msgProp))
                {
                    errorMsg = msgProp.GetString() ?? responseBody;
                }
            }
            catch { }

            return FacebookPostResult.Failed($"خطأ فيسبوك ({response.StatusCode}): {errorMsg}");
        }
    }
}
