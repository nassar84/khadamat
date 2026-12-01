using Khadamat.Application.Common.Models;
using Khadamat.Application.DTOs;
using Khadamat.Application.Interfaces;
using Khadamat.Domain.Entities;
using Khadamat.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using System;
using System.Threading.Tasks;

namespace Khadamat.Infrastructure.Services;

public class SettingsService : ISettingsService
{
    private readonly KhadamatDbContext _context;
    private static bool _schemaEnsured = false;

    public SettingsService(KhadamatDbContext context)
    {
        _context = context;
    }

    private async Task EnsureAppSettingsSchemaAsync()
    {
        if (_schemaEnsured) return;
        try
        {
            await _context.Database.ExecuteSqlRawAsync(@"
                IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('AppSettings') AND name = 'MaxServiceImages')
                    ALTER TABLE AppSettings ADD MaxServiceImages INT NULL;
                IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('AppSettings') AND name = 'MinSupportedMobileVersion')
                    ALTER TABLE AppSettings ADD MinSupportedMobileVersion NVARCHAR(50) NULL;
                IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('AppSettings') AND name = 'MinSupportedMobileBuild')
                    ALTER TABLE AppSettings ADD MinSupportedMobileBuild INT NULL;
                IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('AppSettings') AND name = 'LatestMobileVersion')
                    ALTER TABLE AppSettings ADD LatestMobileVersion NVARCHAR(50) NULL;
                IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('AppSettings') AND name = 'LatestMobileBuild')
                    ALTER TABLE AppSettings ADD LatestMobileBuild INT NULL;
                IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('AppSettings') AND name = 'IsForceUpdateEnabled')
                    ALTER TABLE AppSettings ADD IsForceUpdateEnabled BIT NULL;
                IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('AppSettings') AND name = 'ForceUpdateMessage')
                    ALTER TABLE AppSettings ADD ForceUpdateMessage NVARCHAR(MAX) NULL;
                IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('AppSettings') AND name = 'FacebookAutoPostEnabled')
                    ALTER TABLE AppSettings ADD FacebookAutoPostEnabled BIT NULL;
                IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('AppSettings') AND name = 'FacebookPageId')
                    ALTER TABLE AppSettings ADD FacebookPageId NVARCHAR(100) NULL;
                IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('AppSettings') AND name = 'FacebookPageAccessToken')
                    ALTER TABLE AppSettings ADD FacebookPageAccessToken NVARCHAR(MAX) NULL;
                IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('AppSettings') AND name = 'FacebookPageId2')
                    ALTER TABLE AppSettings ADD FacebookPageId2 NVARCHAR(100) NULL;
                IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('AppSettings') AND name = 'FacebookPageAccessToken2')
                    ALTER TABLE AppSettings ADD FacebookPageAccessToken2 NVARCHAR(MAX) NULL;

                UPDATE AppSettings SET FacebookAutoPostEnabled = 1 WHERE FacebookAutoPostEnabled IS NULL;
                UPDATE AppSettings SET FacebookPageId = N'1449319534921261' WHERE FacebookPageId IS NULL OR FacebookPageId = N'';
                UPDATE AppSettings SET FacebookPageAccessToken = N'EAAPaWUb7EW8BTPGeZCIRqqoEtszxqR1lwiiFTCgMHD7ApreQZBZBe4yvqBFX0S9RxqPqAlbAw9LXZAhMNY9Ug0SgXBwbYjfHCdXxZAiD6ZCqpiKtM00NPEL3iQsZBSYf95n3EafKsZBja5tC5q7FP0YJ601jZCU31q470IYD7XFjyl9wOGEeZAAjY3Nl6R21K4bKLGp5bJY2DJ5eldtsP8WeSoSkSiz9lf4j6vMMLT' WHERE FacebookPageAccessToken IS NULL OR FacebookPageAccessToken = N'';
                EXEC(N'UPDATE AppSettings SET FacebookPageId2 = N''1379596445238519'' WHERE FacebookPageId2 IS NULL OR FacebookPageId2 = N''''');

                UPDATE AppSettings SET MaxServiceImages = 3 WHERE MaxServiceImages IS NULL;
                UPDATE AppSettings SET MaxServicesPerProvider = 10 WHERE MaxServicesPerProvider IS NULL;
                UPDATE AppSettings SET MarketplaceDefaultListingDays = 30 WHERE MarketplaceDefaultListingDays IS NULL;
                UPDATE AppSettings SET MarketplaceMaxListingsPerUser = 10 WHERE MarketplaceMaxListingsPerUser IS NULL;
                UPDATE AppSettings SET MarketplaceRequireApproval = 1 WHERE MarketplaceRequireApproval IS NULL;
                UPDATE AppSettings SET MarketplaceAutoExpire = 1 WHERE MarketplaceAutoExpire IS NULL;
                UPDATE AppSettings SET AllowUserRegistration = 1 WHERE AllowUserRegistration IS NULL;
                UPDATE AppSettings SET RequireEmailVerification = 0 WHERE RequireEmailVerification IS NULL;
                UPDATE AppSettings SET EnableReviewAutoApproval = 1 WHERE EnableReviewAutoApproval IS NULL;
                UPDATE AppSettings SET EnableAppSounds = 1 WHERE EnableAppSounds IS NULL;
                UPDATE AppSettings SET IsMaintenanceMode = 0 WHERE IsMaintenanceMode IS NULL;
                UPDATE AppSettings SET EnableTesterTracking = 0 WHERE EnableTesterTracking IS NULL;
                UPDATE AppSettings SET ShowContactNumbers = 0 WHERE ShowContactNumbers IS NULL;
                UPDATE AppSettings SET RequireLoginToViewContactNumbers = 1 WHERE RequireLoginToViewContactNumbers IS NULL;
                UPDATE AppSettings SET IsForceUpdateEnabled = 0 WHERE IsForceUpdateEnabled IS NULL;
                UPDATE AppSettings SET MinSupportedMobileBuild = 1 WHERE MinSupportedMobileBuild IS NULL;
                UPDATE AppSettings SET LatestMobileBuild = 30 WHERE LatestMobileBuild IS NULL;
                UPDATE AppSettings SET DefaultTheme = N'default' WHERE DefaultTheme IS NULL;
                UPDATE AppSettings SET ApplicationName = N'خدماوي' WHERE ApplicationName IS NULL;
                UPDATE AppSettings SET ApplicationNameAr = N'خدماوي' WHERE ApplicationNameAr IS NULL;
                UPDATE AppSettings SET ApplicationNameEn = N'Khadamawi' WHERE ApplicationNameEn IS NULL;
                UPDATE AppSettings SET PrimaryColor = N'#2563eb' WHERE PrimaryColor IS NULL;
                UPDATE AppSettings SET SecondaryColor = N'#0ea5e9' WHERE SecondaryColor IS NULL;
                UPDATE AppSettings SET ContactEmail = N'khadamawy@gmail.com' WHERE ContactEmail IS NULL;
                UPDATE AppSettings SET ContactPhone = N'' WHERE ContactPhone IS NULL;
            ");
            _schemaEnsured = true;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[SettingsService] EnsureAppSettingsSchemaAsync error: {ex.Message}");
        }
    }

    public async Task<ApiResponse<AppSettingsDto>> GetSettingsAsync()
    {
        try
        {
            await EnsureAppSettingsSchemaAsync();

            var settings = await _context.AppSettings.FirstOrDefaultAsync();
            
            if (settings == null)
            {
                // Seed default settings if not exists
                settings = new AppSettings { ContactEmail = "khadamawy@gmail.com" };
                _context.AppSettings.Add(settings);
                await _context.SaveChangesAsync();
            }
            else if (string.IsNullOrWhiteSpace(settings.ContactEmail))
            {
                settings.ContactEmail = "khadamawy@gmail.com";
                await _context.SaveChangesAsync();
            }

            return ApiResponse<AppSettingsDto>.Succeed(new AppSettingsDto
            {
                ApplicationName = settings.ApplicationName ?? "خدماوي",
                ApplicationNameAr = settings.ApplicationNameAr ?? "خدماوي",
                ApplicationNameEn = settings.ApplicationNameEn ?? "Khadamawi",
                LogoUrl = settings.LogoUrl ?? "",
                ApkFilename = settings.ApkFilename ?? "khadamat.apk",
                ApkIconUrl = settings.ApkIconUrl ?? "",
                PrimaryColor = settings.PrimaryColor ?? "#2563eb",
                SecondaryColor = settings.SecondaryColor ?? "#0ea5e9",
                ContactEmail = settings.ContactEmail ?? "khadamawy@gmail.com",
                ContactPhone = settings.ContactPhone ?? "",
                ContactWhatsApp = settings.ContactWhatsApp ?? "",
                InstaPayNumber = settings.InstaPayNumber ?? "",
                VodafoneCashNumber = settings.VodafoneCashNumber ?? "",
                OtherWalletNumber = settings.OtherWalletNumber ?? "",
                PaymentInstructions = settings.PaymentInstructions ?? "",
                IsMaintenanceMode = settings.IsMaintenanceMode ?? false,
                WelcomeMessage = settings.WelcomeMessage ?? "مرحباً بكم في منصة خدماوي",
                EnableAppSounds = settings.EnableAppSounds ?? true,
                OpenAppSound = settings.OpenAppSound ?? "bic_ring1.mp3",
                FindServiceSound = settings.FindServiceSound ?? "find_service.mp3",
                OpenDetailsSound = settings.OpenDetailsSound ?? "open_details.mp3",
                MessageReceivedSound = settings.MessageReceivedSound ?? "message_received.mp3",
                NotificationReceivedSound = settings.NotificationReceivedSound ?? "notification_received.mp3",
                AllowUserRegistration = settings.AllowUserRegistration ?? true,
                RequireEmailVerification = settings.RequireEmailVerification ?? false,
                MaxServicesPerProvider = settings.MaxServicesPerProvider ?? 10,
                MaxServiceImages = (settings.MaxServiceImages.HasValue && settings.MaxServiceImages.Value > 0) ? settings.MaxServiceImages.Value : 3,
                EnableReviewAutoApproval = settings.EnableReviewAutoApproval ?? true,
                MarketplaceDefaultListingDays = settings.MarketplaceDefaultListingDays ?? 30,
                MarketplaceMaxListingsPerUser = settings.MarketplaceMaxListingsPerUser ?? 10,
                MarketplaceRequireApproval = settings.MarketplaceRequireApproval ?? true,
                MarketplaceAutoExpire = settings.MarketplaceAutoExpire ?? true,
                FacebookUrl = settings.FacebookUrl ?? "",
                TwitterUrl = settings.TwitterUrl ?? "",
                InstagramUrl = settings.InstagramUrl ?? "",
                FacebookAutoPostEnabled = settings.FacebookAutoPostEnabled ?? true,
                FacebookPageId = settings.FacebookPageId ?? "",
                FacebookPageAccessToken = settings.FacebookPageAccessToken ?? "",
                FacebookPageId2 = string.IsNullOrWhiteSpace(settings.FacebookPageId2) ? "1379596445238519" : settings.FacebookPageId2,
                FacebookPageAccessToken2 = settings.FacebookPageAccessToken2 ?? "",
                TermsAndConditions = settings.TermsAndConditions ?? "",
                PrivacyPolicy = settings.PrivacyPolicy ?? "",
                AppShareUrl = settings.AppShareUrl ?? "",
                AppShareText = settings.AppShareText ?? "",
                AppStoreUrl = settings.AppStoreUrl ?? "",
                GooglePlayUrl = settings.GooglePlayUrl ?? "",
                EnableTesterTracking = settings.EnableTesterTracking ?? false,
                ShowContactNumbers = settings.ShowContactNumbers ?? false,
                RequireLoginToViewContactNumbers = settings.RequireLoginToViewContactNumbers ?? true,
                DefaultTheme = settings.DefaultTheme ?? "default",
                MinSupportedMobileVersion = settings.MinSupportedMobileVersion ?? "1.0.0",
                MinSupportedMobileBuild = (settings.MinSupportedMobileBuild.HasValue && settings.MinSupportedMobileBuild.Value > 0) ? settings.MinSupportedMobileBuild.Value : 1,
                LatestMobileVersion = settings.LatestMobileVersion ?? "2.9.8",
                LatestMobileBuild = (settings.LatestMobileBuild.HasValue && settings.LatestMobileBuild.Value > 0) ? settings.LatestMobileBuild.Value : 30,
                IsForceUpdateEnabled = settings.IsForceUpdateEnabled ?? false,
                ForceUpdateMessage = settings.ForceUpdateMessage ?? "يتوفر إصدار جديد وهام من تطبيق خدماوي. يرجى التحديث للمتابعة واستخدام أحدث الميزات."
            });
        }
        catch (Exception ex)
        {
            return ApiResponse<AppSettingsDto>.Fail($"خطأ أثناء جلب الإعدادات: {ex.Message}");
        }
    }

    public async Task<ApiResponse<bool>> UpdateSettingsAsync(UpdateAppSettingsRequest request)
    {
        try
        {
            await EnsureAppSettingsSchemaAsync();

            var settings = await _context.AppSettings.FirstOrDefaultAsync();
            
            if (settings == null)
            {
                settings = new AppSettings();
                _context.AppSettings.Add(settings);
            }

            if (!string.IsNullOrEmpty(request.ApplicationName)) settings.ApplicationName = request.ApplicationName;
            if (!string.IsNullOrEmpty(request.ApplicationNameAr)) settings.ApplicationNameAr = request.ApplicationNameAr;
            if (!string.IsNullOrEmpty(request.ApplicationNameEn)) settings.ApplicationNameEn = request.ApplicationNameEn;
            if (request.LogoUrl != null) settings.LogoUrl = request.LogoUrl;
            if (request.ApkFilename != null) settings.ApkFilename = request.ApkFilename;
            if (request.ApkIconUrl != null) settings.ApkIconUrl = request.ApkIconUrl;
            if (!string.IsNullOrEmpty(request.PrimaryColor)) settings.PrimaryColor = request.PrimaryColor;
            if (!string.IsNullOrEmpty(request.SecondaryColor)) settings.SecondaryColor = request.SecondaryColor;
            if (request.ContactEmail != null) settings.ContactEmail = request.ContactEmail;
            if (request.ContactPhone != null) settings.ContactPhone = request.ContactPhone;
            if (request.ContactWhatsApp != null) settings.ContactWhatsApp = request.ContactWhatsApp;
            if (request.InstaPayNumber != null) settings.InstaPayNumber = request.InstaPayNumber;
            if (request.VodafoneCashNumber != null) settings.VodafoneCashNumber = request.VodafoneCashNumber;
            if (request.OtherWalletNumber != null) settings.OtherWalletNumber = request.OtherWalletNumber;
            if (request.PaymentInstructions != null) settings.PaymentInstructions = request.PaymentInstructions;
            settings.IsMaintenanceMode = request.IsMaintenanceMode;
            settings.EnableAppSounds = request.EnableAppSounds;
            if (request.WelcomeMessage != null) settings.WelcomeMessage = request.WelcomeMessage;
            if (request.OpenAppSound != null) settings.OpenAppSound = request.OpenAppSound;
            if (request.FindServiceSound != null) settings.FindServiceSound = request.FindServiceSound;
            if (request.OpenDetailsSound != null) settings.OpenDetailsSound = request.OpenDetailsSound;
            if (request.MessageReceivedSound != null) settings.MessageReceivedSound = request.MessageReceivedSound;
            if (request.NotificationReceivedSound != null) settings.NotificationReceivedSound = request.NotificationReceivedSound;
            settings.AllowUserRegistration = request.AllowUserRegistration;
            settings.RequireEmailVerification = request.RequireEmailVerification;
            settings.MaxServicesPerProvider = request.MaxServicesPerProvider > 0 ? request.MaxServicesPerProvider : (settings.MaxServicesPerProvider ?? 10);
            settings.MaxServiceImages = request.MaxServiceImages > 0 ? request.MaxServiceImages : 3;
            settings.EnableReviewAutoApproval = request.EnableReviewAutoApproval;
            settings.MarketplaceDefaultListingDays = request.MarketplaceDefaultListingDays > 0 ? request.MarketplaceDefaultListingDays : (settings.MarketplaceDefaultListingDays ?? 30);
            settings.MarketplaceMaxListingsPerUser = request.MarketplaceMaxListingsPerUser > 0 ? request.MarketplaceMaxListingsPerUser : (settings.MarketplaceMaxListingsPerUser ?? 10);
            settings.MarketplaceRequireApproval = request.MarketplaceRequireApproval;
            settings.MarketplaceAutoExpire = request.MarketplaceAutoExpire;
            if (request.FacebookUrl != null) settings.FacebookUrl = request.FacebookUrl;
            if (request.TwitterUrl != null) settings.TwitterUrl = request.TwitterUrl;
            if (request.InstagramUrl != null) settings.InstagramUrl = request.InstagramUrl;
            settings.FacebookAutoPostEnabled = request.FacebookAutoPostEnabled;
            if (request.FacebookPageId != null) settings.FacebookPageId = request.FacebookPageId;
            if (request.FacebookPageAccessToken != null) settings.FacebookPageAccessToken = request.FacebookPageAccessToken;
            if (request.FacebookPageId2 != null) settings.FacebookPageId2 = request.FacebookPageId2;
            if (request.FacebookPageAccessToken2 != null) settings.FacebookPageAccessToken2 = request.FacebookPageAccessToken2;
            if (request.TermsAndConditions != null) settings.TermsAndConditions = request.TermsAndConditions;
            if (request.PrivacyPolicy != null) settings.PrivacyPolicy = request.PrivacyPolicy;
            if (request.AppShareUrl != null) settings.AppShareUrl = request.AppShareUrl;
            if (request.AppShareText != null) settings.AppShareText = request.AppShareText;
            if (request.AppStoreUrl != null) settings.AppStoreUrl = request.AppStoreUrl;
            if (request.GooglePlayUrl != null) settings.GooglePlayUrl = request.GooglePlayUrl;
            if (!string.IsNullOrEmpty(request.DefaultTheme)) settings.DefaultTheme = request.DefaultTheme;
            if (request.MinSupportedMobileVersion != null) settings.MinSupportedMobileVersion = request.MinSupportedMobileVersion;
            settings.MinSupportedMobileBuild = request.MinSupportedMobileBuild > 0 ? request.MinSupportedMobileBuild : (settings.MinSupportedMobileBuild ?? 1);
            if (request.LatestMobileVersion != null) settings.LatestMobileVersion = request.LatestMobileVersion;
            settings.LatestMobileBuild = request.LatestMobileBuild > 0 ? request.LatestMobileBuild : (settings.LatestMobileBuild ?? 30);
            settings.IsForceUpdateEnabled = request.IsForceUpdateEnabled;
            if (request.ForceUpdateMessage != null) settings.ForceUpdateMessage = request.ForceUpdateMessage;
            settings.EnableTesterTracking = request.EnableTesterTracking;
            settings.ShowContactNumbers = request.ShowContactNumbers;
            settings.RequireLoginToViewContactNumbers = request.RequireLoginToViewContactNumbers;
            settings.UpdatedAt = DateTime.UtcNow;

            await _context.SaveChangesAsync();
            return ApiResponse<bool>.Succeed(true, "تم تحديث الإعدادات بنجاح");
        }
        catch (Exception ex)
        {
            return ApiResponse<bool>.Fail($"خطأ في حفظ الإعدادات بقاعدة البيانات: {ex.Message}");
        }
    }
}
