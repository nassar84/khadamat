using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Khadamat.Application.Interfaces;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace Khadamat.WebAPI.Controllers;

/// <summary>
/// Handles image/file uploads for all entity types.
///
/// === FOLDER STRUCTURE (wwwroot/images/) ===
///   maincategories/  → صور الفئات الرئيسية
///   categories/      → صور الفئات الفرعية (المستوى الثاني)
///   subcategories/   → صور التصنيفات الفرعية (المستوى الثالث)
///   services/        → صور الخدمات
///   ads/             → صور الإعلانات
///   marketplace/     → صور المتجر
///   users/           → صور المستخدمين (الصورة الشخصية)
///   placeholders/    → صور افتراضية ثابتة
///   defaults/        → صور default للأنواع المختلفة
///
/// === NAMING CONVENTION ===
///   {timestamp_ms}_{guid_n}{ext}
///   مثال: 1749754465123_a3f2b1c4d5e6f7a8b9c0d1e2f3a4b5c6.jpg
///
/// === DATABASE STORAGE ===
///   يُخزَّن في قاعدة البيانات اسم الملف فقط (بدون المجلد):
///   مثال: "1749754465123_a3f2b1c4d5e6f7a8b9c0d1e2f3a4b5c6.jpg"
///
/// === PATH RESOLUTION (BlazorUI / API) ===
///   ImagePathResolver.Service("filename.jpg")      → "images/services/filename.jpg"
///   ImagePathResolver.MainCategory("filename.jpg") → "images/maincategories/filename.jpg"
///   ImagePathResolver.Category("filename.jpg")     → "images/categories/filename.jpg"
///   ImagePathResolver.SubCategory("filename.jpg")  → "images/subcategories/filename.jpg"
///   ImagePathResolver.Ad("filename.jpg")           → "images/ads/filename.jpg"
///   ImagePathResolver.MarketplaceItem("filename.jpg") → "images/marketplace/filename.jpg"
///   ImagePathResolver.User("filename.jpg")         → "images/users/filename.jpg"
/// </summary>
[ApiController]
[Route("v1/upload")]
[Authorize]
[RequestSizeLimit(45 * 1024 * 1024)]
[RequestFormLimits(MultipartBodyLengthLimit = 45 * 1024 * 1024)]
public class UploadController : ControllerBase
{
    private readonly Khadamat.Application.Interfaces.IImageStorageService _imageStorage;
    private readonly Khadamat.Application.Interfaces.IAnimatedImageService _animatedImageService;
    private readonly IWebHostEnvironment _env;

    public UploadController(
        Khadamat.Application.Interfaces.IImageStorageService imageStorage,
        Khadamat.Application.Interfaces.IAnimatedImageService animatedImageService,
        IWebHostEnvironment env)
    {
        _imageStorage = imageStorage;
        _animatedImageService = animatedImageService;
        _env = env;
    }

    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".webp", ".gif", ".jfif", ".bmp", ".svg", ".heic", ".heif", ".avif", ".ico"
    };

    /// <summary>
    /// Allowed upload types and their corresponding folder names.
    /// المجلد الفيزيائي = wwwroot/images/{folder}
    /// </summary>
    private static readonly Dictionary<string, string> AllowedTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        { "maincategories",  "maincategories"  },   // فئات رئيسية
        { "categories",      "categories"      },   // فئات فرعية
        { "subcategories",   "subcategories"   },   // تصنيفات فرعية
        { "services",        "services"        },   // خدمات
        { "ads",             "ads"             },   // إعلانات
        { "marketplace",     "marketplace"     },   // متجر
        { "users",           "users"           },   // مستخدمون
        { "menu",            "menu"            },   // منيو ومنتجات الخدمات
        { "orders",          "orders"          },   // روشتات وصور الطلبات
        { "general",         "general"         },   // عام
        { "hero",            ""                },   // hero banners (saved directly in images/)
    };

    private const long MaxFileSizeBytes = 35 * 1024 * 1024; // 35 MB

    /// <summary>
    /// Upload a single image file. Returns the filename ONLY (not the full path).
    ///
    /// POST /v1/upload?type=services
    /// POST /v1/upload?type=maincategories
    /// POST /v1/upload?type=categories
    /// POST /v1/upload?type=subcategories
    /// POST /v1/upload?type=ads
    /// POST /v1/upload?type=marketplace
    /// POST /v1/upload?type=users
    ///
    /// Response:
    /// {
    ///   "success": true,
    ///   "filename": "1749754465123_abc123.jpg",   ← save this in DB
    ///   "url": "/images/services/1749754465123_abc123.jpg",  ← full relative URL
    ///   "type": "services"
    /// }
    /// </summary>
    [HttpPost]
    [AllowAnonymous]
    public async Task<IActionResult> UploadImage(IFormFile file, [FromQuery] string type = "services")
    {
        if (file == null || file.Length == 0)
            return BadRequest(new { success = false, message = "لم يتم إرسال ملف" });

        if (file.Length > MaxFileSizeBytes)
            return BadRequest(new { success = false, message = $"حجم الملف يتجاوز الحد المسموح ({MaxFileSizeBytes / 1024 / 1024} MB)" });

        var ext = Path.GetExtension(file.FileName);
        if (!AllowedExtensions.Contains(ext))
            return BadRequest(new { success = false, message = "نوع الملف غير مدعوم. الصيغ المدعومة: JPG, PNG, WEBP, GIF, JFIF, BMP, SVG, HEIC" });

        // Validate and resolve folder
        if (!AllowedTypes.TryGetValue(type, out var folder))
        {
            return BadRequest(new { success = false, message = $"نوع الرفع غير مدعوم: {type}. المدعوم: {string.Join(", ", AllowedTypes.Keys)}" });
        }

        try
        {
            var folderPath = _imageStorage.GetFolderPath(folder);

            // Handle SVG separately (vector, no rasterization or ImageSharp needed)
            if (ext.Equals(".svg", StringComparison.OrdinalIgnoreCase))
            {
                var svgName = $"{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}_{Guid.NewGuid():N}.svg";
                var svgPath = Path.Combine(folderPath, svgName);
                await using (var outStream = new FileStream(svgPath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, useAsync: true))
                {
                    await file.CopyToAsync(outStream);
                }

                return Ok(new
                {
                    success  = true,
                    filename = svgName,
                    url      = $"/images/{folder}/{svgName}",
                    type     = folder,
                    sizeKb   = Math.Round(new FileInfo(svgPath).Length / 1024.0, 1),
                    message  = "تم رفع الصورة بنجاح"
                });
            }

            var (maxWidth, maxHeight, targetQuality, maxOutputBytes) = folder switch
            {
                "users" => (400, 400, 80, 80 * 1024L),                                // صور المستخدمين (15-35 KB)
                "maincategories" or "categories" or "subcategories" => (512, 512, 85, 100 * 1024L), // أيقونات الفئات (25-50 KB)
                "hero" => (1920, 1080, 82, 350 * 1024L),                               // بنرات الصفحة الرئيسية
                "services" => (1080, 1080, 75, 120 * 1024L),                            // صور الخدمات (بحد أقصى مثالي 120 KB وبجودة فائقة)
                "menu" => (600, 600, 68, 45 * 1024L),                                   // منتجات ومنيو الخدمات (أصغر حجم ممكن بصيغة WebP فائقة السرعة)
                "orders" => (1600, 1600, 82, 180 * 1024L),                              // روشتات ومرفقات الطلبات (دقة عالية ووضوح تام لنصوص الروشتات والوصفات الطبية مع حجم WebP خفيف جداً)
                _ => (1200, 1200, 78, 200 * 1024L)                                      // المتجر والإعلانات
            };

            var webpName = $"{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}_{Guid.NewGuid():N}.webp";
            var webpPath = Path.Combine(folderPath, webpName);

            using var inputStream = file.OpenReadStream();
            using var img = await Image.LoadAsync<Rgba32>(inputStream);

            // 1. تدوير الصورة تلقائياً حسب توجيه الكاميرا (EXIF Orientation) لصور الهواتف
            img.Mutate(x => x.AutoOrient());

            // 2. إزالة كافة بيانات EXIF / IPTC / XMP غير الضرورية لتقليص حجم الملف إلى الحد الأدنى الصافي بدون مساس بجودة البكسلات
            img.Metadata.ExifProfile = null;
            img.Metadata.IptcProfile = null;
            img.Metadata.XmpProfile = null;

            // 3. ضبط الأبعاد القصوى مع الحفاظ على النسبة والتناسب وبأعلى خوارزمية تنعيم Lanczos3 (عدم تكبير الصور الأصغر)
            if (img.Width > maxWidth || img.Height > maxHeight)
            {
                img.Mutate(x => x.Resize(new ResizeOptions
                {
                    Size = new Size(maxWidth, maxHeight),
                    Mode = ResizeMode.Max,
                    Sampler = KnownResamplers.Lanczos3
                }));
            }

            // 4. ترميز الصورة بصيغة WebP بأعلى دقة ضغط وخوارزمية (Method = BestQuality) وجودة ممتازة
            var webpEncoder = new WebpEncoder
            {
                FileFormat = WebpFileFormatType.Lossy,
                Quality = targetQuality,
                TransparentColorMode = WebpTransparentColorMode.Preserve,
                Method = WebpEncodingMethod.BestQuality
            };

            await using (var outStream = new FileStream(webpPath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, useAsync: true))
            {
                await img.SaveAsync(outStream, webpEncoder);
            }

            // 5. فحص تكيفي للحجم للتأكد من عدم تجاوز الحد الأقصى المطلوب حتى مع الصور ذات التفاصيل المعقدة
            var fileInfo = new FileInfo(webpPath);
            if (fileInfo.Exists && fileInfo.Length > maxOutputBytes)
            {
                var compressedEncoder = new WebpEncoder
                {
                    FileFormat = WebpFileFormatType.Lossy,
                    Quality = Math.Max(55, targetQuality - 12),
                    TransparentColorMode = WebpTransparentColorMode.Preserve,
                    Method = WebpEncodingMethod.BestQuality
                };

                await using (var outStream = new FileStream(webpPath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, useAsync: true))
                {
                    await img.SaveAsync(outStream, compressedEncoder);
                }
            }

            return Ok(new
            {
                success  = true,
                filename = webpName,                          // ← يُخزن في قاعدة البيانات
                url      = $"/images/{folder}/{webpName}",   // ← رابط العرض
                type     = folder,
                sizeKb   = Math.Round(new FileInfo(webpPath).Length / 1024.0, 1),
                message  = "تم رفع ومعالجة الصورة بنجاح بصيغة WebP بحجم مثالي"
            });
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[UploadController] Error saving file: {ex.Message}");
            return StatusCode(500, new { success = false, message = "حدث خطأ أثناء رفع الملف" });
        }
    }

    /// <summary>
    /// Merges multiple images into a high-quality animated WebP ad image with transitions.
    /// POST /v1/upload/animated-ad
    /// </summary>
    [HttpPost("animated-ad")]
    [AllowAnonymous]
    public async Task<IActionResult> UploadAnimatedAd(
        [FromForm] List<IFormFile>? files,
        [FromQuery] string transition = "fade",
        [FromQuery] int displaySeconds = 2,
        [FromQuery] int transitionMs = 500)
    {
        var formFiles = (Request?.Form?.Files != null && Request.Form.Files.Count > 0) 
            ? Request.Form.Files.ToList() 
            : (files ?? new List<IFormFile>());

        if (formFiles == null || formFiles.Count < 2)
            return BadRequest(new { success = false, message = "يجب اختيار صورتين على الأقل لتوليد صورة متحركة" });

        if (formFiles.Count > 15)
            return BadRequest(new { success = false, message = "الحد الأقصى للدمج هو 15 صورة" });

        foreach (var file in formFiles)
        {
            if (file.Length > MaxFileSizeBytes)
                return BadRequest(new { success = false, message = $"حجم إحدى الصور يتجاوز {MaxFileSizeBytes / 1024 / 1024} MB" });

            var ext = Path.GetExtension(file.FileName);
            if (!AllowedExtensions.Contains(ext))
                return BadRequest(new { success = false, message = $"صيغة الملف {file.FileName} غير مدعومة" });
        }

        try
        {
            var transType = transition?.ToLowerInvariant() switch
            {
                "slide" or "slideleft" => ImageTransitionType.SlideLeft,
                "slideright" => ImageTransitionType.SlideRight,
                "zoom" or "zoomfade" => ImageTransitionType.ZoomFade,
                "flash" or "glow" => ImageTransitionType.FlashGlow,
                _ => ImageTransitionType.CrossFade
            };

            var options = new AnimatedImageOptions
            {
                Transition = transType,
                DisplayDurationMs = Math.Clamp(displaySeconds * 1000, 1000, 6000),
                TransitionDurationMs = Math.Clamp(transitionMs, 300, 1000),
                MaxWidth = 1200,
                MaxHeight = 600,
                Quality = 78
            };

            var streams = new List<Stream>();
            try
            {
                foreach (var file in formFiles)
                {
                    var ms = new MemoryStream();
                    await file.CopyToAsync(ms);
                    ms.Position = 0;
                    streams.Add(ms);
                }

                var animatedBytes = await _animatedImageService.CreateAnimatedWebpAsync(streams, options);

                var folderPath = _imageStorage.GetFolderPath("ads");
                var webpName = $"{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}_{Guid.NewGuid():N}.webp";
                var webpPath = Path.Combine(folderPath, webpName);

                await System.IO.File.WriteAllBytesAsync(webpPath, animatedBytes);

                return Ok(new
                {
                    success = true,
                    filename = webpName,
                    url = $"/images/ads/{webpName}",
                    type = "ads",
                    sizeKb = Math.Round(animatedBytes.Length / 1024.0, 1),
                    message = "تم دمج الصور وتوليد الصورة المتحركة بنجاح!"
                });
            }
            finally
            {
                foreach (var s in streams)
                    await s.DisposeAsync();
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[UploadController] Error generating animated image: {ex.Message}");
            return StatusCode(500, new { success = false, message = "حدث خطأ أثناء دمج وتوليد الصورة المتحركة" });
        }
    }

    /// <summary>
    /// Delete an uploaded image by filename and type.
    /// DELETE /v1/upload?type=services&filename=1749754465123_abc123.jpg
    /// </summary>
    /// <summary>
    /// Get all active hero slider images.
    /// GET /v1/upload/hero
    /// </summary>
    [HttpGet("hero")]
    [AllowAnonymous]
    public IActionResult GetHeroImages()
    {
        try
        {
            var folderPath = _imageStorage.GetFolderPath("");
            var list = new List<Khadamat.Application.DTOs.HeroItemDto>();

            // Check slots 1 to 10
            for (int slot = 1; slot <= 10; slot++)
            {
                var patterns = slot == 1 
                    ? new[] { "hero_banner1.webp", "hero_banner.webp", "hero_banner1.png", "hero_banner.png", "hero_banner1.jpg", "hero_banner.jpg" }
                    : new[] { $"hero_banner{slot}.webp", $"hero_banner{slot}.png", $"hero_banner{slot}.jpg", $"hero_banner{slot}.jpeg" };

                string? foundFile = null;
                foreach (var name in patterns)
                {
                    var p = Path.Combine(folderPath, name);
                    if (System.IO.File.Exists(p))
                    {
                        foundFile = name;
                        break;
                    }
                }

                if (foundFile != null)
                {
                    list.Add(new Khadamat.Application.DTOs.HeroItemDto
                    {
                        Slot = slot,
                        Filename = foundFile,
                        Url = $"images/{foundFile}"
                    });
                }
            }

            return Ok(list);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[UploadController] GetHeroImages error: {ex.Message}");
            return StatusCode(500, new { success = false, message = ex.Message });
        }
    }

    /// <summary>
    /// Upload a hero banner image (saved as images/hero_banner{slot}.webp).
    /// POST /v1/upload/hero?slot=1  (slot = 1 to 10)
    /// Returns: { success, filename, url }
    /// </summary>
    [HttpPost("hero")]
    [Authorize(Policy = "RequireAdmin")]
    public async Task<IActionResult> UploadHeroImage(IFormFile file, [FromQuery] int slot = 1)
    {
        if (file == null || file.Length == 0)
            return BadRequest(new { success = false, message = "لم يتم إرسال ملف" });

        if (file.Length > MaxFileSizeBytes)
            return BadRequest(new { success = false, message = $"حجم الملف يتجاوز {MaxFileSizeBytes / 1024 / 1024} MB" });

        var ext = Path.GetExtension(file.FileName);
        if (!AllowedExtensions.Contains(ext))
            return BadRequest(new { success = false, message = "نوع الملف غير مدعوم. الصيغ المدعومة: JPG, PNG, WEBP, GIF, JFIF, BMP" });

        if (slot < 1 || slot > 10)
            return BadRequest(new { success = false, message = "slot يجب أن يكون بين 1 و 10" });

        try
        {
            var folderPath = _imageStorage.GetFolderPath("");

            // Clean up old files for this slot first
            var existingPatterns = slot == 1
                ? new[] { "hero_banner1.webp", "hero_banner.webp", "hero_banner.png", "hero_banner1.png", "hero_banner.jpg", "hero_banner1.jpg" }
                : new[] { $"hero_banner{slot}.webp", $"hero_banner{slot}.png", $"hero_banner{slot}.jpg", $"hero_banner{slot}.jpeg" };

            foreach (var p in existingPatterns)
            {
                var pPath = Path.Combine(folderPath, p);
                if (System.IO.File.Exists(pPath))
                {
                    try { System.IO.File.Delete(pPath); } catch { }
                }
            }

            var targetName = slot == 1 ? "hero_banner1.webp" : $"hero_banner{slot}.webp";
            var targetPath = Path.Combine(folderPath, targetName);

            using var inputStream = file.OpenReadStream();
            using var img = await Image.LoadAsync<Rgba32>(inputStream);

            img.Mutate(x => x.AutoOrient());
            img.Metadata.ExifProfile = null;
            img.Metadata.IptcProfile = null;
            img.Metadata.XmpProfile = null;

            // Resize if dimensions exceed 1920x1080
            if (img.Width > 1920 || img.Height > 1080)
            {
                img.Mutate(x => x.Resize(new ResizeOptions
                {
                    Size = new Size(1920, 1080),
                    Mode = ResizeMode.Max,
                    Sampler = KnownResamplers.Lanczos3
                }));
            }

            var webpEncoder = new WebpEncoder
            {
                FileFormat = WebpFileFormatType.Lossy,
                Quality = 85,
                TransparentColorMode = WebpTransparentColorMode.Preserve,
                Method = WebpEncodingMethod.BestQuality
            };

            await using (var outStream = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, useAsync: true))
            {
                await img.SaveAsync(outStream, webpEncoder);
            }

            // Also maintain legacy hero_banner.png for slot 1 so any old cache or reference is supported
            if (slot == 1)
            {
                try
                {
                    var legacyPng = Path.Combine(folderPath, "hero_banner.png");
                    await using var pngStream = new FileStream(legacyPng, FileMode.Create, FileAccess.Write, FileShare.None, 4096, useAsync: true);
                    await img.SaveAsPngAsync(pngStream);
                }
                catch { }
            }

            return Ok(new
            {
                success = true,
                filename = targetName,
                url = $"/images/{targetName}",
                slot = slot,
                message = $"تم رفع ومعالجة صورة Hero #{slot} بنجاح"
            });
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[UploadController] Hero upload error: {ex.Message}");
            return StatusCode(500, new { success = false, message = "حدث خطأ أثناء معالجة وحفظ الصورة: " + ex.Message });
        }
    }

    /// <summary>
    /// Delete a hero banner image by slot.
    /// DELETE /v1/upload/hero?slot=2
    /// </summary>
    [HttpDelete("hero")]
    [Authorize(Policy = "RequireAdmin")]
    public IActionResult DeleteHeroImage([FromQuery] int slot)
    {
        if (slot < 1 || slot > 10)
            return BadRequest(new { success = false, message = "slot يجب أن يكون بين 1 و 10" });

        try
        {
            var folderPath = _imageStorage.GetFolderPath("");
            var existingPatterns = slot == 1
                ? new[] { "hero_banner1.webp", "hero_banner.webp", "hero_banner.png", "hero_banner1.png", "hero_banner.jpg", "hero_banner1.jpg" }
                : new[] { $"hero_banner{slot}.webp", $"hero_banner{slot}.png", $"hero_banner{slot}.jpg", $"hero_banner{slot}.jpeg" };

            bool deletedAny = false;
            foreach (var p in existingPatterns)
            {
                var pPath = Path.Combine(folderPath, p);
                if (System.IO.File.Exists(pPath))
                {
                    try
                    {
                        System.IO.File.Delete(pPath);
                        deletedAny = true;
                    }
                    catch { }
                }
            }

            return Ok(new
            {
                success = true,
                slot = slot,
                message = deletedAny ? $"تم حذف صورة Hero #{slot} بنجاح" : $"لم يتم العثور على صورة لـ Hero #{slot}"
            });
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[UploadController] DeleteHeroImage error: {ex.Message}");
            return StatusCode(500, new { success = false, message = "حدث خطأ أثناء الحذف: " + ex.Message });
        }
    }

    /// <summary>
    /// Upload an audio/sound file for system and notification tones.
    /// Saved directly to wwwroot/sounds/{filename}
    /// </summary>
    [HttpPost("sound")]
    [Authorize(Policy = "RequireAdmin")]
    public async Task<IActionResult> UploadSound(IFormFile file)
    {
        if (file == null || file.Length == 0)
            return BadRequest(new { success = false, message = "لم يتم اختيار ملف صوتي" });

        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        var allowedSoundExts = new[] { ".mp3", ".wav", ".ogg", ".m4a" };
        if (!allowedSoundExts.Contains(ext))
            return BadRequest(new { success = false, message = "صيغة الصوت غير مدعومة. الصيغ المسموحة: MP3, WAV, OGG, M4A" });

        var soundsDir = Path.Combine(_env.WebRootPath, "sounds");
        if (!Directory.Exists(soundsDir)) Directory.CreateDirectory(soundsDir);

        var safeName = Path.GetFileNameWithoutExtension(file.FileName)
            .Replace(" ", "_")
            .Replace("-", "_");
        safeName = System.Text.RegularExpressions.Regex.Replace(safeName, @"[^a-zA-Z0-9_]", "");
        if (string.IsNullOrWhiteSpace(safeName)) safeName = "sound";

        var fileName = $"{safeName}_{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}{ext}";
        var targetPath = Path.Combine(soundsDir, fileName);

        using (var stream = new FileStream(targetPath, FileMode.Create))
        {
            await file.CopyToAsync(stream);
        }

        return Ok(new
        {
            success = true,
            filename = fileName,
            url = $"/sounds/{fileName}",
            message = "تم رفع النغمة الصوتية بنجاح"
        });
    }

    [HttpDelete]
    [Authorize(Policy = "RequireAdmin")]
    public IActionResult DeleteImage([FromQuery] string type, [FromQuery] string filename)
    {
        if (!AllowedTypes.TryGetValue(type, out var folder))
            return BadRequest(new { success = false, message = "نوع غير صحيح" });

        // Prevent path traversal
        if (filename.Contains("..") || filename.Contains("/") || filename.Contains("\\"))
            return BadRequest(new { success = false, message = "اسم الملف غير صحيح" });

        if (!_imageStorage.FileExists(folder, filename))
            return NotFound(new { success = false, message = "الملف غير موجود" });

        _imageStorage.DeleteFile(folder, filename);
        return Ok(new { success = true, message = "تم حذف الصورة" });
    }
}
