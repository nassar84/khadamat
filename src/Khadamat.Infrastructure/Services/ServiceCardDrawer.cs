using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Runtime.Versioning;
using System.Threading.Tasks;
using Khadamat.Domain.Entities;
using QRCoder;

namespace Khadamat.Infrastructure.Services;

[SupportedOSPlatform("windows")]
public static class ServiceCardDrawer
{
    private const int TargetWidth = 1200;
    private const int TargetHeight = 630;
    private const int CardMargin = 28;
    private const int HeaderHeight = 65;
    private const int FooterHeight = 100;

    private static Font CreateSafeFont(string preferredFamily, float size, FontStyle style = FontStyle.Regular)
    {
        string[] candidates = { preferredFamily, "Tajawal", "Segoe UI", "Tahoma", "Arial", FontFamily.GenericSansSerif.Name };
        foreach (var family in candidates)
        {
            try
            {
                return new Font(family, size, style);
            }
            catch { }
        }
        return new Font(FontFamily.GenericSansSerif, size, style);
    }

    public static async Task<byte[]> GenerateCardPngBytesAsync(
        Service service,
        string serviceUrl,
        string? sourceImagePath,
        string? logoPath)
    {
        using var bmp = new Bitmap(TargetWidth, TargetHeight, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);

        g.SmoothingMode = SmoothingMode.HighQuality;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;

        // 1. Festive Background (Warm soft celebration gradient)
        using (var bgBrush = new LinearGradientBrush(
            new Point(0, 0), new Point(TargetWidth, TargetHeight),
            Color.FromArgb(243, 244, 246), Color.FromArgb(254, 249, 195)))
        {
            g.FillRectangle(bgBrush, 0, 0, TargetWidth, TargetHeight);
        }

        // 2. Ornate Festive Outer Border (Double Gold Ribbon Borders)
        try
        {
            DrawFestiveOrnateBorder(g, TargetWidth, TargetHeight);
        }
        catch { }

        // 3. Inner White Card
        int cardW = TargetWidth - (CardMargin * 2);
        int cardH = TargetHeight - (CardMargin * 2);
        var cardRect = new Rectangle(CardMargin, CardMargin, cardW, cardH);
        using (var cardBg = new SolidBrush(Color.White))
        {
            DrawRoundedRectangle(g, cardBg, null, cardRect, 14);
        }

        // 4. Top Celebration Banner Ribbon
        var headerRect = new Rectangle(CardMargin, CardMargin, cardW, HeaderHeight);
        using (var headerBrush = new LinearGradientBrush(
            new Point(CardMargin, CardMargin),
            new Point(CardMargin + cardW, CardMargin + HeaderHeight),
            Color.FromArgb(180, 83, 9),    // Warm Amber/Gold
            Color.FromArgb(217, 119, 6)))   // Golden Orange
        {
            DrawTopRoundedRectangle(g, headerBrush, headerRect, 14);
        }

        // Draw Logo on the banner if available
        if (!string.IsNullOrEmpty(logoPath) && File.Exists(logoPath))
        {
            try
            {
                using var logoImg = Image.FromFile(logoPath);
                g.DrawImage(logoImg, CardMargin + cardW - 60, CardMargin + 12, 42, 42);
            }
            catch { }
        }

        // Header Title
        using (var headerFont = CreateSafeFont("Segoe UI", 18, FontStyle.Bold))
        using (var whiteBrush = new SolidBrush(Color.White))
        {
            var sf = new StringFormat
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center,
                FormatFlags = StringFormatFlags.DirectionRightToLeft
            };
            g.DrawString("نرحب بانضمامكم إلى عائلة «مجتمع خدماوي»!", headerFont, whiteBrush, new RectangleF(headerRect.X + 40, headerRect.Y, headerRect.Width - 80, headerRect.Height), sf);
        }
        // Sparkle accents next to header text
        try
        {
            DrawSparkle(g, CardMargin + 115, CardMargin + 32, 12, Color.FromArgb(254, 240, 138));
            DrawSparkle(g, CardMargin + cardW - 115, CardMargin + 32, 12, Color.FromArgb(254, 240, 138));
        }
        catch { }

        // 5. Service Body (Image on Right, Details on Left)
        int bodyY = CardMargin + HeaderHeight;
        int bodyH = cardH - HeaderHeight - FooterHeight;
        int imgPanelW = 420;
        int detailsPanelW = cardW - imgPanelW;

        // Draw Right Photo Panel
        try
        {
            await DrawImagePanelAsync(g, service, sourceImagePath, CardMargin + detailsPanelW, bodyY, imgPanelW, bodyH);
        }
        catch { }

        // Draw Left Details Panel
        try
        {
            DrawDetailsPanel(g, service, CardMargin, bodyY, detailsPanelW, bodyH);
        }
        catch { }

        // 6. Bottom Brand Gradient Footer Bar
        int footY = CardMargin + cardH - FooterHeight;
        try
        {
            DrawFooter(g, serviceUrl, CardMargin, footY, cardW, FooterHeight);
        }
        catch { }

        // 7. Festive Decorations Overlay (Balloons, Fireworks bursts, Confetti, Streamers)
        try
        {
            DrawFestiveDecorations(g, TargetWidth, TargetHeight);
        }
        catch { }

        using var ms = new MemoryStream();
        try
        {
            bmp.Save(ms, ImageFormat.Png);
        }
        catch
        {
            using var cloned = new Bitmap(bmp);
            cloned.Save(ms, ImageFormat.Png);
        }
        return ms.ToArray();
    }

    private static void DrawFestiveOrnateBorder(Graphics g, int width, int height)
    {
        int borderPad = 14;
        var outerBorderRect = new Rectangle(borderPad, borderPad, width - (borderPad * 2), height - (borderPad * 2));
        using (var goldPen = new Pen(Color.FromArgb(217, 119, 6), 5))
        {
            DrawRoundedRectangle(g, null, goldPen, outerBorderRect, 18);
        }
        var innerBorderRect = new Rectangle(borderPad + 6, borderPad + 6, width - ((borderPad + 6) * 2), height - ((borderPad + 6) * 2));
        using (var thinGoldPen = new Pen(Color.FromArgb(245, 158, 11), 2) { DashStyle = DashStyle.Dash })
        {
            DrawRoundedRectangle(g, null, thinGoldPen, innerBorderRect, 14);
        }
    }

    private static async Task DrawImagePanelAsync(Graphics g, Service service, string? sourceImagePath, int x, int y, int w, int h)
    {
        var imgRect = new Rectangle(x, y, w, h);
        using (var imgBgBrush = new LinearGradientBrush(
            new Point(x, y), new Point(x + w, y + h),
            Color.FromArgb(15, 23, 42), Color.FromArgb(30, 41, 59)))
        {
            g.FillRectangle(imgBgBrush, imgRect);
        }

        // Draw Service Photo
        if (!string.IsNullOrEmpty(sourceImagePath) && File.Exists(sourceImagePath))
        {
            try
            {
                using var pngStream = new MemoryStream();
                using (var sharpImg = await SixLabors.ImageSharp.Image.LoadAsync(sourceImagePath))
                {
                    await SixLabors.ImageSharp.ImageExtensions.SaveAsPngAsync(sharpImg, pngStream);
                }
                pngStream.Position = 0;
                using var gdiImg = Image.FromStream(pngStream);
                const int pad = 18;
                int maxW = w - (pad * 2);
                int maxH = h - (pad * 2);
                float ratio = Math.Min((float)maxW / gdiImg.Width, (float)maxH / gdiImg.Height);
                int destW = (int)(gdiImg.Width * ratio);
                int destH = (int)(gdiImg.Height * ratio);
                int destX = x + (w - destW) / 2;
                int destY = y + (h - destH) / 2;

                g.DrawImage(gdiImg, destX, destY, destW, destH);
            }
            catch { }
        }

        // Rating Badge (Top-Right on photo)
        using (var rBg = new SolidBrush(Color.FromArgb(230, 15, 23, 42)))
        using (var rPen = new Pen(Color.FromArgb(251, 191, 36), 2))
        using (var rFont = CreateSafeFont("Arial", 15, FontStyle.Bold))
        using (var rYellow = new SolidBrush(Color.FromArgb(251, 191, 36)))
        {
            var rRect = new Rectangle(x + w - 120, y + 14, 105, 38);
            DrawRoundedRectangle(g, rBg, rPen, rRect, 8);
            var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString("★ 5.0", rFont, rYellow, new RectangleF(rRect.X, rRect.Y, rRect.Width, rRect.Height), sf);
        }

        // Price Badge (Bottom-Right on photo)
        string priceText = service.Price.HasValue && service.Price.Value > 0
            ? $"{service.Price.Value:N0} ج.م"
            : "حسب الاتفاق";

        using (var pBg = new SolidBrush(Color.FromArgb(16, 185, 129)))
        using (var pFont = CreateSafeFont("Segoe UI", 15, FontStyle.Bold))
        using (var pWhite = new SolidBrush(Color.White))
        {
            var pRect = new Rectangle(x + 16, y + h - 52, 130, 40);
            DrawRoundedRectangle(g, pBg, null, pRect, 10);
            var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(priceText, pFont, pWhite, new RectangleF(pRect.X, pRect.Y, pRect.Width, pRect.Height), sf);
        }
    }

    private static void DrawDetailsPanel(Graphics g, Service service, int x, int y, int w, int h)
    {
        var detRect = new Rectangle(x, y, w, h);
        using (var detBg = new SolidBrush(Color.White))
        {
            g.FillRectangle(detBg, detRect);
        }
        using (var divPen = new Pen(Color.FromArgb(226, 232, 240), 2))
        {
            g.DrawLine(divPen, x + w, y, x + w, y + h);
        }

        var rtl = new StringFormat { FormatFlags = StringFormatFlags.DirectionRightToLeft, Alignment = StringAlignment.Near };
        var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };

        // 1. Service Title (Large Bold Arabic)
        using (var titleFont = CreateSafeFont("Segoe UI", 24, FontStyle.Bold))
        using (var titleBrush = new SolidBrush(Color.FromArgb(15, 23, 42)))
        {
            g.DrawString(service.Name, titleFont, titleBrush, new RectangleF(x + 25, y + 16, w - 50, 55), rtl);
        }

        // 2. Badges: Category & Location
        int bY = y + 76;
        string categoryName = service.SubCategory?.Name ?? service.Category?.Name ?? "خدمات عامة";
        using (var catBg = new SolidBrush(Color.FromArgb(224, 242, 254)))
        using (var catPen = new Pen(Color.FromArgb(186, 230, 253), 1))
        using (var catTxt = new SolidBrush(Color.FromArgb(3, 105, 161)))
        using (var catF = CreateSafeFont("Segoe UI", 12, FontStyle.Bold))
        {
            var cRect = new Rectangle(x + w - 310, bY, 285, 38);
            DrawRoundedRectangle(g, catBg, catPen, cRect, 8);
            g.DrawString($"التصنيف: {categoryName}", catF, catTxt, new RectangleF(cRect.X, cRect.Y, cRect.Width, cRect.Height), center);
        }

        // Location Pill
        var gov = service.City?.Governorate?.Governorate_Name_AR ?? "";
        var city = service.City?.City_Name_AR ?? "";
        string locationText;
        if (!string.IsNullOrWhiteSpace(gov) && !string.IsNullOrWhiteSpace(city))
            locationText = $"{gov} - {city}";
        else if (!string.IsNullOrWhiteSpace(service.Address))
            locationText = service.Address;
        else if (!string.IsNullOrWhiteSpace(city))
            locationText = city;
        else if (!string.IsNullOrWhiteSpace(gov))
            locationText = gov;
        else
            locationText = "مصر";

        if (locationText.Length > 36) locationText = locationText.Substring(0, 34) + "...";

        using (var locBg = new SolidBrush(Color.FromArgb(254, 242, 242)))
        using (var locPen = new Pen(Color.FromArgb(254, 202, 202), 1))
        using (var locTxt = new SolidBrush(Color.FromArgb(185, 28, 28)))
        using (var locF = CreateSafeFont("Segoe UI", 12, FontStyle.Bold))
        {
            var lRect = new Rectangle(x + 25, bY, 360, 38);
            DrawRoundedRectangle(g, locBg, locPen, lRect, 8);
            g.DrawString(locationText, locF, locTxt, new RectangleF(lRect.X, lRect.Y, lRect.Width, lRect.Height), center);
        }

        // 3. Description
        int descY = bY + 48;
        string desc = !string.IsNullOrWhiteSpace(service.Description)
            ? service.Description.Trim()
            : "خدمة معتمدة ومميزة ضمن شبكة مزودي خدمات منصة وتطبيق خدماوي.";
        if (desc.Length > 200) desc = desc.Substring(0, 197) + "...";

        using (var dBoxBg = new SolidBrush(Color.FromArgb(248, 250, 252)))
        using (var dBoxPen = new Pen(Color.FromArgb(226, 232, 240), 1))
        using (var dTxt = new SolidBrush(Color.FromArgb(51, 65, 85)))
        using (var dFont = CreateSafeFont("Segoe UI", 14, FontStyle.Regular))
        {
            var dRect = new Rectangle(x + 25, descY, w - 50, 105);
            DrawRoundedRectangle(g, dBoxBg, dBoxPen, dRect, 10);
            g.DrawString(desc, dFont, dTxt, new RectangleF(dRect.X + 15, dRect.Y + 12, dRect.Width - 30, dRect.Height - 24), rtl);
        }

        // 4. Contacts Row
        int cY = descY + 115;
        string? phone = !string.IsNullOrWhiteSpace(service.Phone1) ? service.Phone1 : service.Phone2;
        string? wa = !string.IsNullOrWhiteSpace(service.WhatsApp) ? service.WhatsApp : phone;

        if (!string.IsNullOrWhiteSpace(phone))
        {
            using var phBg = new SolidBrush(Color.FromArgb(254, 226, 226));
            using var phPen = new Pen(Color.FromArgb(252, 165, 165), 1);
            using var phTxt = new SolidBrush(Color.FromArgb(153, 27, 27));
            using var cFont = CreateSafeFont("Segoe UI", 15, FontStyle.Bold);

            var phRect = new Rectangle(x + w - 325, cY, 300, 44);
            DrawRoundedRectangle(g, phBg, phPen, phRect, 10);
            g.DrawString($"اتصال: {phone}", cFont, phTxt, new RectangleF(phRect.X, phRect.Y, phRect.Width, phRect.Height), center);
        }

        if (!string.IsNullOrWhiteSpace(wa))
        {
            using var waBg = new SolidBrush(Color.FromArgb(220, 252, 231));
            using var waPen = new Pen(Color.FromArgb(134, 239, 172), 1);
            using var waTxt = new SolidBrush(Color.FromArgb(21, 128, 61));
            using var cFont = CreateSafeFont("Segoe UI", 15, FontStyle.Bold);

            var waRect = new Rectangle(x + 25, cY, 330, 44);
            DrawRoundedRectangle(g, waBg, waPen, waRect, 10);
            g.DrawString($"واتساب: {wa}", cFont, waTxt, new RectangleF(waRect.X, waRect.Y, waRect.Width, waRect.Height), center);
        }
    }

    private static void DrawFooter(Graphics g, string serviceUrl, int x, int y, int w, int h)
    {
        var footRect = new Rectangle(x, y, w, h);
        using (var footBrush = new LinearGradientBrush(
            new Point(x, y), new Point(x + w, y + h),
            Color.FromArgb(9, 30, 58), Color.FromArgb(21, 115, 71)))
        {
            DrawBottomRoundedRectangle(g, footBrush, footRect, 14);
        }

        var rtl = new StringFormat { FormatFlags = StringFormatFlags.DirectionRightToLeft, Alignment = StringAlignment.Near };

        // QR Code in Footer — رمز تحميل التطبيق من الموقع
        try
        {
            Image? qrImg = null;
            string qrStorePath = Path.Combine(AppContext.BaseDirectory, "wwwroot", "images", "khadamawy_qr_store.png");
            if (!File.Exists(qrStorePath))
            {
                var alt = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "images", "khadamawy_qr_store.png");
                if (File.Exists(alt)) qrStorePath = alt;
            }

            if (File.Exists(qrStorePath))
            {
                qrImg = Image.FromFile(qrStorePath);
            }
            else
            {
                using var qrGen = new QRCodeGenerator();
                using var qrData = qrGen.CreateQrCode("https://khadamawy.eis-dev.com/qr", QRCodeGenerator.ECCLevel.M);
                using var pngQr = new PngByteQRCode(qrData);
                byte[] qrBytes = pngQr.GetGraphic(5);
                using var qrMs = new MemoryStream(qrBytes);
                qrImg = Image.FromStream(qrMs);
            }

            int qrSize = 78;
            int qrX = x + w - qrSize - 20;
            int qrY = y + 11;
            using (var wBrush = new SolidBrush(Color.White))
            {
                DrawRoundedRectangle(g, wBrush, null, new Rectangle(qrX - 3, qrY - 3, qrSize + 6, qrSize + 6), 6);
            }
            g.DrawImage(qrImg, qrX, qrY, qrSize, qrSize);
            qrImg.Dispose();

            using var qFont = CreateSafeFont("Segoe UI", 12, FontStyle.Bold);
            using var wTxt = new SolidBrush(Color.White);
            g.DrawString("امسح الكود\nلتحميل التطبيق", qFont, wTxt, new RectangleF(qrX - 140, y + 18, 130, 65), rtl);
        }
        catch { }

        // Footer promo text
        using (var p1Font = CreateSafeFont("Segoe UI", 16, FontStyle.Bold))
        using (var p2Font = CreateSafeFont("Segoe UI", 12, FontStyle.Regular))
        using (var wTxt = new SolidBrush(Color.White))
        using (var gTxt = new SolidBrush(Color.FromArgb(226, 232, 240)))
        {
            g.DrawString("مجتمع وتطبيق خدماوي — سوق الخدمات والأعمال الأول في مصر", p1Font, wTxt, new RectangleF(x + 25, y + 18, 650, 35), rtl);
            g.DrawString("حمّل التطبيق الآن مجاناً من Google Play وتواصل مع أصحاب المهن مباشرة", p2Font, gTxt, new RectangleF(x + 25, y + 54, 650, 30), rtl);
        }
    }

    private static void DrawFestiveDecorations(Graphics g, int width, int height)
    {
        // 1. Balloon Clusters on Left and Right corners
        // Left Cluster
        DrawBalloon(g, 40, 25, 42, 54, Color.FromArgb(239, 68, 68), Color.FromArgb(248, 113, 113), -15); // Red
        DrawBalloon(g, 72, 10, 44, 56, Color.FromArgb(234, 179, 8), Color.FromArgb(253, 224, 71), 10);   // Gold
        DrawBalloon(g, 55, 55, 38, 48, Color.FromArgb(59, 130, 246), Color.FromArgb(147, 197, 253), -5);  // Blue
        DrawBalloon(g, 90, 45, 36, 46, Color.FromArgb(236, 72, 153), Color.FromArgb(249, 168, 212), 20); // Pink

        // Right Cluster
        DrawBalloon(g, width - 110, 10, 44, 56, Color.FromArgb(16, 185, 129), Color.FromArgb(110, 231, 183), -12); // Emerald
        DrawBalloon(g, width - 75, 22, 42, 54, Color.FromArgb(249, 115, 22), Color.FromArgb(253, 186, 116), 15);   // Orange
        DrawBalloon(g, width - 125, 50, 38, 50, Color.FromArgb(168, 85, 247), Color.FromArgb(216, 180, 254), -8);  // Purple
        DrawBalloon(g, width - 85, 55, 36, 46, Color.FromArgb(234, 179, 8), Color.FromArgb(253, 224, 71), 18);    // Gold

        // 2. Confetti & Streamers (Party crackers and fireworks bursts)
        Color[] confettiColors = new[]
        {
            Color.FromArgb(239, 68, 68),   // Red
            Color.FromArgb(234, 179, 8),    // Gold
            Color.FromArgb(16, 185, 129),   // Green
            Color.FromArgb(59, 130, 246),   // Blue
            Color.FromArgb(236, 72, 153),   // Pink
            Color.FromArgb(168, 85, 247),   // Purple
            Color.FromArgb(249, 115, 22)    // Orange
        };

        var rand = new Random(12345);

        // Top edge confetti & sparkles
        for (int i = 0; i < 45; i++)
        {
            int cx = rand.Next(15, width - 15);
            int cy = rand.Next(8, 75);
            int size = rand.Next(6, 12);
            var color = confettiColors[rand.Next(confettiColors.Length)];

            int type = rand.Next(4);
            if (type == 0)
            {
                using var brush = new SolidBrush(color);
                var state = g.Save();
                g.TranslateTransform(cx, cy);
                g.RotateTransform(rand.Next(-45, 45));
                g.FillRectangle(brush, -size / 2, -size / 4, size, size / 2);
                g.Restore(state);
            }
            else if (type == 1)
            {
                using var brush = new SolidBrush(color);
                g.FillEllipse(brush, cx, cy, size, size);
            }
            else if (type == 2)
            {
                DrawSparkle(g, cx, cy, size + 2, Color.FromArgb(245, 158, 11));
            }
            else
            {
                using var pen = new Pen(color, 2.5f);
                g.DrawArc(pen, cx, cy, size * 2, size, rand.Next(0, 180), rand.Next(90, 270));
            }
        }

        // Side edges confetti
        for (int i = 0; i < 25; i++)
        {
            int lx = rand.Next(6, 30);
            int ly = rand.Next(80, height - 80);
            var lColor = confettiColors[rand.Next(confettiColors.Length)];
            using (var lBrush = new SolidBrush(lColor))
                g.FillEllipse(lBrush, lx, ly, 7, 7);

            int rx = rand.Next(width - 30, width - 6);
            int ry = rand.Next(80, height - 80);
            var rColor = confettiColors[rand.Next(confettiColors.Length)];
            using (var rBrush = new SolidBrush(rColor))
                g.FillEllipse(rBrush, rx, ry, 7, 7);
        }

        // Bottom edge sparkles & confetti
        for (int i = 0; i < 30; i++)
        {
            int bx = rand.Next(20, width - 20);
            int by = rand.Next(height - 35, height - 8);
            var bColor = confettiColors[rand.Next(confettiColors.Length)];
            if (rand.Next(2) == 0)
            {
                DrawSparkle(g, bx, by, rand.Next(6, 12), Color.FromArgb(251, 191, 36));
            }
            else
            {
                using var brush = new SolidBrush(bColor);
                g.FillEllipse(brush, bx, by, 6, 6);
            }
        }
    }

    private static void DrawBalloon(Graphics g, int x, int y, int w, int h, Color baseColor, Color highlightColor, float angle)
    {
        var state = g.Save();
        g.TranslateTransform(x + w / 2, y + h / 2);
        g.RotateTransform(angle);

        // String
        using (var stringPen = new Pen(Color.FromArgb(160, 100, 100, 100), 1.5f))
        {
            var path = new GraphicsPath();
            path.AddBezier(0, h / 2, -6, h / 2 + 15, 8, h / 2 + 30, 0, h / 2 + 45);
            g.DrawPath(stringPen, path);
        }

        // Balloon body with 3D gradient
        using (var balloonPath = new GraphicsPath())
        {
            balloonPath.AddEllipse(-w / 2, -h / 2, w, h);
            using (var brush = new LinearGradientBrush(
                new Point(-w / 2, -h / 2),
                new Point(w / 2, h / 2),
                highlightColor,
                baseColor))
            {
                g.FillPath(brush, balloonPath);
            }
        }

        // Highlight shine
        using (var shineBrush = new SolidBrush(Color.FromArgb(180, 255, 255, 255)))
        {
            g.FillEllipse(shineBrush, -w / 3, -h / 3, w / 4, h / 5);
        }

        // Balloon knot
        using (var knotBrush = new SolidBrush(baseColor))
        {
            Point[] knotPoints = new[]
            {
                new Point(0, h / 2 - 2),
                new Point(-4, h / 2 + 4),
                new Point(4, h / 2 + 4)
            };
            g.FillPolygon(knotBrush, knotPoints);
        }

        g.Restore(state);
    }

    private static void DrawSparkle(Graphics g, int x, int y, int radius, Color color)
    {
        using var brush = new SolidBrush(color);
        Point[] starPoints = new[]
        {
            new Point(x, y - radius),
            new Point(x + radius / 3, y - radius / 3),
            new Point(x + radius, y),
            new Point(x + radius / 3, y + radius / 3),
            new Point(x, y + radius),
            new Point(x - radius / 3, y + radius / 3),
            new Point(x - radius, y),
            new Point(x - radius / 3, y - radius / 3)
        };
        g.FillPolygon(brush, starPoints);
    }

    private static void DrawRoundedRectangle(Graphics g, Brush? brush, Pen? pen, Rectangle bounds, int cornerRadius)
    {
        using var path = new GraphicsPath();
        int diameter = cornerRadius * 2;
        var arc = new Rectangle(bounds.Location, new Size(diameter, diameter));

        path.AddArc(arc, 180, 90);
        arc.X = bounds.Right - diameter;
        path.AddArc(arc, 270, 90);
        arc.Y = bounds.Bottom - diameter;
        path.AddArc(arc, 0, 90);
        arc.X = bounds.Left;
        path.AddArc(arc, 90, 90);
        path.CloseFigure();

        if (brush != null) g.FillPath(brush, path);
        if (pen != null) g.DrawPath(pen, path);
    }

    private static void DrawTopRoundedRectangle(Graphics g, Brush brush, Rectangle bounds, int cornerRadius)
    {
        using var path = new GraphicsPath();
        int diameter = cornerRadius * 2;
        var arc = new Rectangle(bounds.Location, new Size(diameter, diameter));

        path.AddArc(arc, 180, 90);
        arc.X = bounds.Right - diameter;
        path.AddArc(arc, 270, 90);
        path.AddLine(bounds.Right, bounds.Bottom, bounds.Left, bounds.Bottom);
        path.CloseFigure();

        g.FillPath(brush, path);
    }

    private static void DrawBottomRoundedRectangle(Graphics g, Brush brush, Rectangle bounds, int cornerRadius)
    {
        using var path = new GraphicsPath();
        int diameter = cornerRadius * 2;
        path.AddLine(bounds.Left, bounds.Top, bounds.Right, bounds.Top);
        var arc = new Rectangle(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter);
        path.AddArc(arc, 0, 90);
        arc.X = bounds.Left;
        path.AddArc(arc, 90, 90);
        path.CloseFigure();

        g.FillPath(brush, path);
    }
}
