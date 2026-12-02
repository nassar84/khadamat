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
    private readonly IAnimatedImageService _animatedImageService;
    private readonly IServiceCardService _serviceCardService;
    private readonly IWebHostEnvironment _env;
    private readonly IConfiguration _configuration;
    private readonly ILogger<FacebookPostService> _logger;

    public FacebookPostService(
        KhadamatDbContext context,
        HttpClient httpClient,
        IImageStorageService imageStorage,
        IAnimatedImageService animatedImageService,
        IServiceCardService serviceCardService,
        IWebHostEnvironment env,
        IConfiguration configuration,
        ILogger<FacebookPostService> logger)
    {
        _context = context;
        _httpClient = httpClient;
        _imageStorage = imageStorage;
        _animatedImageService = animatedImageService;
        _serviceCardService = serviceCardService;
        _env = env;
        _configuration = configuration;
        _logger = logger;
    }

    private sealed record FacebookPageTarget(string Label, string PageId, string AccessToken);

    public async Task<FacebookPostResult> PostServiceWelcomeAsync(int serviceId, CancellationToken cancellationToken = default)
    {
        try
        {
            // 1. Get Facebook credentials for all configured pages
            var (pages, missingTokenPages, isEnabled) = await GetFacebookPagesConfigAsync(cancellationToken);
            if (!isEnabled)
            {
                _logger.LogInformation("[FacebookPost] Auto-post is disabled in settings. Skipping service {ServiceId}", serviceId);
                return FacebookPostResult.Failed("النشر التلقائي على فيسبوك معطل في إعدادات النظام.");
            }

            if (pages.Count == 0)
            {
                _logger.LogWarning("[FacebookPost] No Facebook Page ID + Access Token pairs are configured. Skipping service {ServiceId}", serviceId);
                return FacebookPostResult.Failed("معرّف صفحة فيسبوك أو توكن الوصول غير محدد في إعدادات النظام.");
            }

            foreach (var missingId in missingTokenPages)
            {
                _logger.LogWarning("[FacebookPost] Secondary Facebook Page {PageId} is configured without an access token; skipping it for service {ServiceId}.", missingId, serviceId);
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

            // 5. Ensure service card image exists on disk or generate it
            var cardBytes = await EnsureServiceCardImageBytesAsync(service, serviceUrl);

            // Collect candidate photos: Card first, followed by real service gallery photos
            var candidatePhotos = new List<(byte[] bytes, string fileName)>();
            if (cardBytes.Length > 0)
            {
                candidatePhotos.Add((cardBytes, $"card_{service.Id}.png"));
            }

            var webRoot = _env.WebRootPath ?? Path.Combine(_env.ContentRootPath, "wwwroot");
            var candidateImageUrls = new List<string>();

            if (!string.IsNullOrEmpty(service.ImageUrl))
            {
                candidateImageUrls.Add(service.ImageUrl);
            }
            if (service.Images != null)
            {
                foreach (var img in service.Images.OrderBy(i => i.DisplayOrder))
                {
                    if (!string.IsNullOrEmpty(img.ImageUrl) && !candidateImageUrls.Contains(img.ImageUrl))
                    {
                        candidateImageUrls.Add(img.ImageUrl);
                    }
                }
            }

            foreach (var imgUrl in candidateImageUrls)
            {
                if (candidatePhotos.Count >= 5) break; // Maximum 5 frames in animated GIF

                if (imgUrl.Contains("/gen/") || imgUrl.Contains("/placeholders/")) continue;

                string cleanName = imgUrl.TrimStart('/').Replace("images/services/", "").Replace("images/", "");
                string? diskPath = _imageStorage.GetFilePath("services", cleanName);
                if (!File.Exists(diskPath))
                {
                    var fallback = Path.Combine(webRoot, "images", "services", cleanName);
                    if (File.Exists(fallback)) diskPath = fallback;
                    else diskPath = null;
                }

                if (diskPath != null && File.Exists(diskPath))
                {
                    try
                    {
                        var bytes = await File.ReadAllBytesAsync(diskPath, cancellationToken);
                        if (bytes.Length > 2000)
                        {
                            candidatePhotos.Add((bytes, Path.GetFileName(diskPath)));
                        }
                    }
                    catch { }
                }
            }

            // Decide image to publish: If multiple candidate photos exist, generate a single animated GIF!
            byte[] postImageBytes;
            string postImageFileName;
            bool isAnimated = false;

            if (candidatePhotos.Count > 1)
            {
                try
                {
                    var streams = candidatePhotos.Select(p => (Stream)new MemoryStream(p.bytes)).ToList();
                    try
                    {
                        var gifOptions = new AnimatedImageOptions
                        {
                            MaxWidth = 800,
                            MaxHeight = 500,
                            DisplayDurationMs = 2400,
                            TransitionDurationMs = 400,
                            Transition = ImageTransitionType.CrossFade
                        };
                        postImageBytes = await _animatedImageService.CreateAnimatedGifAsync(streams, gifOptions);
                        postImageFileName = $"service_{service.Id}_welcome.gif";
                        isAnimated = true;
                        _logger.LogInformation("[FacebookPost] Generated animated GIF for service {ServiceId} from {Count} images ({SizeKb:F1} KB)",
                            service.Id, candidatePhotos.Count, postImageBytes.Length / 1024.0);
                    }
                    finally
                    {
                        foreach (var s in streams) s.Dispose();
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "[FacebookPost] Could not generate animated GIF for service {ServiceId}, falling back to static card", service.Id);
                    postImageBytes = candidatePhotos[0].bytes;
                    postImageFileName = candidatePhotos[0].fileName;
                }
            }
            else if (candidatePhotos.Count == 1)
            {
                postImageBytes = candidatePhotos[0].bytes;
                postImageFileName = candidatePhotos[0].fileName;
            }
            else
            {
                return FacebookPostResult.Failed("لا توجد صور لنشرها.");
            }

            // 4. Build post caption text and first comment
            var caption = BuildWelcomePostCaption(service, serviceUrl, appStoreUrl, isAnimated);
            var commentText = BuildWelcomeFirstComment(service, serviceUrl, appStoreUrl);

            // 6. Publish to all configured Facebook pages
            var succeededPostIds = new System.Collections.Generic.List<string>();
            var succeededLabels = new System.Collections.Generic.List<string>();
            var failedMessages = new System.Collections.Generic.List<string>();
            string? firstPhotoId = null;

            foreach (var page in pages)
            {
                var pageResult = await PublishPhotoToPageAsync(page.PageId, page.AccessToken, caption, postImageBytes, postImageFileName, cancellationToken);
                if (pageResult.Success)
                {
                    var postId = pageResult.PostId ?? "success";
                    succeededPostIds.Add(postId);
                    succeededLabels.Add($"{page.Label} ({page.PageId})");
                    firstPhotoId ??= pageResult.PhotoId;

                    if (!string.IsNullOrEmpty(pageResult.PostId))
                    {
                        await PostCommentToFacebookPostAsync(pageResult.PostId, page.AccessToken, commentText, cancellationToken);
                    }
                }
                else
                {
                    failedMessages.Add($"{page.Label} ({page.PageId}): {pageResult.ErrorMessage}");
                }
            }

            if (succeededPostIds.Count > 0)
            {
                var summary = $"تم النشر على {succeededPostIds.Count} صفحة: {string.Join(" و ", succeededLabels)}.";
                if (failedMessages.Count > 0)
                {
                    summary += $" | تعذر النشر على: {string.Join(" | ", failedMessages)}";
                }
                else if (missingTokenPages.Count > 0)
                {
                    summary += $" | تنبيه: الصفحة ({string.Join(", ", missingTokenPages)}) بانتظار إضافة التوكن الخاص بها في الإعدادات.";
                }
                return FacebookPostResult.Succeeded(string.Join(", ", succeededPostIds), firstPhotoId, summary);
            }

            return FacebookPostResult.Failed(string.Join(" | ", failedMessages));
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
            var (pages, missingTokenPages, _) = await GetFacebookPagesConfigAsync(cancellationToken);
            if (pages.Count == 0)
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

            var succeededPostIds = new System.Collections.Generic.List<string>();
            var succeededLabels = new System.Collections.Generic.List<string>();
            var failedMessages = new System.Collections.Generic.List<string>();
            string? firstPhotoId = null;

            foreach (var page in pages)
            {
                FacebookPostResult pageResult = (imageBytes != null && imageBytes.Length > 0)
                    ? await PublishPhotoToPageAsync(page.PageId, page.AccessToken, postCaption, imageBytes, fileName, cancellationToken)
                    : await PublishTextToPageFeedAsync(page.PageId, page.AccessToken, postCaption, cancellationToken);

                if (pageResult.Success)
                {
                    succeededPostIds.Add(pageResult.PostId ?? "success");
                    succeededLabels.Add($"{page.Label} ({page.PageId})");
                    firstPhotoId ??= pageResult.PhotoId;
                }
                else
                {
                    failedMessages.Add($"{page.Label} ({page.PageId}): {pageResult.ErrorMessage}");
                }
            }

            if (succeededPostIds.Count > 0)
            {
                var summary = $"تم نشر المنشور التجريبي بنجاح على: {string.Join(" و ", succeededLabels)}.";
                if (failedMessages.Count > 0)
                {
                    summary += $" | فشل النشر على: {string.Join(" | ", failedMessages)}";
                }
                if (missingTokenPages.Count > 0)
                {
                    summary += $" | تنبيه: الصفحة ({string.Join(", ", missingTokenPages)}) لم يُضف لها توكن الوصول الخاص بها بعد.";
                }
                return FacebookPostResult.Succeeded(string.Join(", ", succeededPostIds), firstPhotoId, summary);
            }

            return FacebookPostResult.Failed(string.Join(" | ", failedMessages));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[FacebookPost] Test post failed: {Message}", ex.Message);
            return FacebookPostResult.Failed($"فشل اختبار النشر: {ex.Message}");
        }
    }

    private async Task<(System.Collections.Generic.List<FacebookPageTarget> Pages, System.Collections.Generic.List<string> MissingTokenPageIds, bool IsEnabled)> GetFacebookPagesConfigAsync(CancellationToken cancellationToken = default)
    {
        var settings = await _context.AppSettings.FirstOrDefaultAsync(cancellationToken);

        bool isEnabled = settings?.FacebookAutoPostEnabled ?? true;
        if (bool.TryParse(_configuration["Facebook:AutoPostEnabled"], out var cfgEnabled))
        {
            isEnabled = isEnabled && cfgEnabled;
        }

        var pages = new System.Collections.Generic.List<FacebookPageTarget>();
        var missingTokenPageIds = new System.Collections.Generic.List<string>();

        void TryAddPage(string label, string? dbPageId, string? cfgPageId, string? dbToken, string? cfgToken)
        {
            var pid = !string.IsNullOrWhiteSpace(dbPageId) ? dbPageId.Trim() : cfgPageId?.Trim();
            var tok = !string.IsNullOrWhiteSpace(dbToken) ? dbToken.Trim() : cfgToken?.Trim();

            if (string.IsNullOrWhiteSpace(pid)) return;
            if (pages.Any(p => string.Equals(p.PageId, pid, StringComparison.OrdinalIgnoreCase))) return;

            if (!string.IsNullOrWhiteSpace(tok))
            {
                pages.Add(new FacebookPageTarget(label, pid, tok));
            }
            else
            {
                missingTokenPageIds.Add(pid);
            }
        }

        TryAddPage("الصفحة الأولى (مجتمع خدماوي)", settings?.FacebookPageId, _configuration["Facebook:PageId"], settings?.FacebookPageAccessToken, _configuration["Facebook:PageAccessToken"]);
        TryAddPage("الصفحة الثانية (MyKhadamawy)", settings?.FacebookPageId2, _configuration["Facebook:PageId2"] ?? "1379596445238519", settings?.FacebookPageAccessToken2, _configuration["Facebook:PageAccessToken2"]);

        return (pages, missingTokenPageIds, isEnabled);
    }

    private static string BuildWelcomeFirstComment(Service service, string serviceUrl, string appStoreUrl)
    {
        var wa = !string.IsNullOrWhiteSpace(service.WhatsApp) ? service.WhatsApp : (!string.IsNullOrWhiteSpace(service.Phone1) ? service.Phone1 : service.Phone2);
        var sbComment = new System.Text.StringBuilder();
        sbComment.AppendLine("👋 يسعدنا تواصلكم المباشر مع صاحب الخدمة:");
        if (!string.IsNullOrWhiteSpace(wa))
        {
            var cleanWa = System.Text.RegularExpressions.Regex.Replace(wa, @"[^\d]", "");
            if (cleanWa.StartsWith("01")) cleanWa = "2" + cleanWa;
            sbComment.AppendLine($"💬 لمحادثة واتساب مباشرة: https://wa.me/{cleanWa}");
        }
        sbComment.AppendLine($"🌐 صفحة الخدمة على المنصة: {serviceUrl}");
        sbComment.AppendLine($"📲 حمل تطبيق خدماوي مجاناً: {appStoreUrl}");
        return sbComment.ToString().Trim();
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

    private string BuildWelcomePostCaption(Service service, string serviceUrl, string appStoreUrl, bool isAnimated = false)
    {
        var categoryName = service.SubCategory?.Name ?? service.Category?.Name ?? "خدمات عامة";

        var sb = new System.Text.StringBuilder();
        sb.AppendLine("🎉 عيلة «مجتمع خدماوي» بتكبر بيكم ومعاكم كل يوم! 🚀✨");
        sb.AppendLine("يا أهلاً وسهلاً.. رحبوا معانا بأحدث خدمة انضمت للمنصة والتطبيق: 👏🌟");
        sb.AppendLine();
        sb.AppendLine($"⭐ اسم الخدمة: {service.Name}");
        sb.AppendLine($"🗂️ نوع الخدمة / التصنيف: {categoryName}");
        sb.AppendLine();
        if (isAnimated)
        {
            sb.AppendLine("🎬 شاهد الصورة المتحركة المرفقة بالمنشور لمتابعة كارت الخدمة ونماذج الأعمال! 👆✨");
        }
        else
        {
            sb.AppendLine("📌 كل تفاصيل الخدمة وأرقام التواصل ومواعيد العمل والأسعار موضحة بكارت الخدمة المرفق بالمنشور! 👆🎨");
        }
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

        // 1. Ensure high-quality branded card is generated/cached via ServiceCardService
        try
        {
            await _serviceCardService.GenerateCardAsync(service.Id, force: false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[FacebookPost] Could not generate card via ServiceCardService for service {ServiceId}: {Message}", service.Id, ex.Message);
        }

        var cardPath = _imageStorage.GetFilePath("share_cards", $"card_{service.Id}.png");
        var fallbackCardPath = Path.Combine(webRoot, "images", "share_cards", $"card_{service.Id}.png");

        string? existingPath = File.Exists(cardPath) ? cardPath : (File.Exists(fallbackCardPath) ? fallbackCardPath : null);
        if (existingPath != null)
        {
            try
            {
                var existingInfo = new FileInfo(existingPath);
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
        var mime = ext == ".jpg" || ext == ".jpeg" ? "image/jpeg" : (ext == ".gif" ? "image/gif" : (ext == ".webp" ? "image/webp" : "image/png"));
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

    private async Task<FacebookPostResult> PublishMultiPhotoAlbumAsync(
        string pageId,
        string accessToken,
        string caption,
        System.Collections.Generic.List<(byte[] bytes, string fileName)> photos,
        CancellationToken cancellationToken)
    {
        if (photos == null || photos.Count == 0)
        {
            return FacebookPostResult.Failed("لا توجد صور لنشرها.");
        }

        // If only 1 photo, use standard single photo publish
        if (photos.Count == 1)
        {
            return await PublishPhotoToPageAsync(pageId, accessToken, caption, photos[0].bytes, photos[0].fileName, cancellationToken);
        }

        var uploadedPhotoIds = new System.Collections.Generic.List<string>();

        // Step 1: Upload each photo as unpublished (published=false)
        for (int i = 0; i < photos.Count; i++)
        {
            try
            {
                var photo = photos[i];
                var uploadUrl = $"https://graph.facebook.com/v19.0/{pageId}/photos";
                using var form = new MultipartFormDataContent();
                form.Add(new StringContent(accessToken), "access_token");
                form.Add(new StringContent("false"), "published");

                var imageContent = new ByteArrayContent(photo.bytes);
                var ext = Path.GetExtension(photo.fileName).ToLowerInvariant();
                var mime = ext == ".jpg" || ext == ".jpeg" ? "image/jpeg" : (ext == ".webp" ? "image/webp" : "image/png");
                imageContent.Headers.ContentType = new MediaTypeHeaderValue(mime);
                form.Add(imageContent, "source", photo.fileName);

                _logger.LogInformation("[FacebookPost] Uploading unpublished album photo #{Index} ({FileName}, {Size} bytes) to Page {PageId}", i + 1, photo.fileName, photo.bytes.Length, pageId);

                var uploadResp = await _httpClient.PostAsync(uploadUrl, form, cancellationToken);
                var respBody = await uploadResp.Content.ReadAsStringAsync(cancellationToken);

                if (uploadResp.IsSuccessStatusCode)
                {
                    using var doc = JsonDocument.Parse(respBody);
                    if (doc.RootElement.TryGetProperty("id", out var idProp))
                    {
                        var photoId = idProp.GetString();
                        if (!string.IsNullOrEmpty(photoId))
                        {
                            uploadedPhotoIds.Add(photoId);
                        }
                    }
                }
                else
                {
                    _logger.LogWarning("[FacebookPost] Failed to upload album photo #{Index}: {Response}", i + 1, respBody);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[FacebookPost] Exception uploading album photo #{Index}: {Message}", i + 1, ex.Message);
            }
        }

        // Fallback to single photo if batch failed
        if (uploadedPhotoIds.Count <= 1)
        {
            _logger.LogWarning("[FacebookPost] Album upload had only {Count} successful photo IDs. Falling back to single photo post.", uploadedPhotoIds.Count);
            return await PublishPhotoToPageAsync(pageId, accessToken, caption, photos[0].bytes, photos[0].fileName, cancellationToken);
        }

        // Step 2: Publish feed story attaching all uploaded media
        try
        {
            var feedUrl = $"https://graph.facebook.com/v19.0/{pageId}/feed";
            var formParams = new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, string>>
            {
                new("access_token", accessToken),
                new("message", caption)
            };

            for (int i = 0; i < uploadedPhotoIds.Count; i++)
            {
                formParams.Add(new System.Collections.Generic.KeyValuePair<string, string>($"attached_media[{i}]", $"{{\"media_fbid\":\"{uploadedPhotoIds[i]}\"}}"));
            }

            using var formContent = new FormUrlEncodedContent(formParams);
            _logger.LogInformation("[FacebookPost] Publishing multi-photo album post with {Count} photos on Page {PageId}", uploadedPhotoIds.Count, pageId);

            var feedResp = await _httpClient.PostAsync(feedUrl, formContent, cancellationToken);
            var feedRespBody = await feedResp.Content.ReadAsStringAsync(cancellationToken);

            if (feedResp.IsSuccessStatusCode)
            {
                using var doc = JsonDocument.Parse(feedRespBody);
                var postId = doc.RootElement.TryGetProperty("id", out var idProp) ? idProp.GetString() : "success";
                _logger.LogInformation("[FacebookPost] Successfully published multi-photo album post {PostId} with {Count} photos", postId, uploadedPhotoIds.Count);
                return FacebookPostResult.Succeeded(postId ?? "success", uploadedPhotoIds[0]);
            }
            else
            {
                _logger.LogError("[FacebookPost] Error creating feed story with attached_media: {Body}. Falling back to single photo.", feedRespBody);
                return await PublishPhotoToPageAsync(pageId, accessToken, caption, photos[0].bytes, photos[0].fileName, cancellationToken);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[FacebookPost] Exception creating multi-photo feed post: {Message}. Falling back to single photo.", ex.Message);
            return await PublishPhotoToPageAsync(pageId, accessToken, caption, photos[0].bytes, photos[0].fileName, cancellationToken);
        }
    }

    private async Task<bool> PostCommentToFacebookPostAsync(
        string postId,
        string accessToken,
        string commentMessage,
        CancellationToken cancellationToken)
    {
        try
        {
            var url = $"https://graph.facebook.com/v19.0/{postId}/comments";
            var form = new System.Collections.Generic.Dictionary<string, string>
            {
                ["access_token"] = accessToken,
                ["message"] = commentMessage
            };
            var response = await _httpClient.PostAsync(url, new FormUrlEncodedContent(form), cancellationToken);
            var respBody = await response.Content.ReadAsStringAsync(cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                _logger.LogInformation("[FacebookPost] Successfully posted first comment on post {PostId}", postId);
                return true;
            }
            else
            {
                _logger.LogWarning("[FacebookPost] Failed to post first comment on post {PostId}: {Response}", postId, respBody);
                return false;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[FacebookPost] Could not post first comment on post {PostId}: {Message}", postId, ex.Message);
            return false;
        }
    }
}
