namespace Khadamat.Application.DTOs;

public class AppSettingsDto
{
    public string ApplicationName { get; set; } = string.Empty;
    public string ApplicationNameAr { get; set; } = string.Empty;
    public string ApplicationNameEn { get; set; } = string.Empty;
    public string LogoUrl { get; set; } = string.Empty;
    
    // APK Settings
    public string ApkFilename { get; set; } = string.Empty;
    public string ApkIconUrl { get; set; } = string.Empty;

    public string PrimaryColor { get; set; } = string.Empty;
    public string SecondaryColor { get; set; } = string.Empty;
    public string DefaultTheme { get; set; } = "default";
    public string ContactEmail { get; set; } = "khadamawy@gmail.com";
    public string ContactPhone { get; set; } = string.Empty;
    
    // Contact & Payments (InstaPay, Vodafone Cash, Wallets)
    public string ContactWhatsApp { get; set; } = string.Empty;
    public string InstaPayNumber { get; set; } = string.Empty;
    public string VodafoneCashNumber { get; set; } = string.Empty;
    public string OtherWalletNumber { get; set; } = string.Empty;
    public string PaymentInstructions { get; set; } = string.Empty;

    public bool IsMaintenanceMode { get; set; }
    public string WelcomeMessage { get; set; } = string.Empty;

    // Sound Settings
    public bool EnableAppSounds { get; set; } = true;
    public string OpenAppSound { get; set; } = string.Empty;
    public string FindServiceSound { get; set; } = string.Empty;
    public string OpenDetailsSound { get; set; } = string.Empty;
    public string MessageReceivedSound { get; set; } = string.Empty;
    public string NotificationReceivedSound { get; set; } = string.Empty;

    // System Features Control
    public bool AllowUserRegistration { get; set; }
    public bool RequireEmailVerification { get; set; }
    public int MaxServicesPerProvider { get; set; }
    public int MaxServiceImages { get; set; } = 3; // الحد الأقصى لصور الخدمة
    public bool EnableReviewAutoApproval { get; set; }
    public bool EnableTesterTracking { get; set; } = false;
    public bool ShowContactNumbers { get; set; } = false;
    public bool RequireLoginToViewContactNumbers { get; set; } = true;

    // Marketplace Settings (Adding these as they probably exist in entity but missed in DTO)
    public int MarketplaceDefaultListingDays { get; set; } = 30;
    public int MarketplaceMaxListingsPerUser { get; set; } = 10;
    public bool MarketplaceRequireApproval { get; set; } = true;
    public bool MarketplaceAutoExpire { get; set; } = true;

    // App Info & Social
    public string FacebookUrl { get; set; } = string.Empty;
    public string TwitterUrl { get; set; } = string.Empty;
    public string InstagramUrl { get; set; } = string.Empty;

    // Facebook Page Auto-Post Settings
    public bool FacebookAutoPostEnabled { get; set; } = true;
    public string FacebookPageId { get; set; } = string.Empty;
    public string FacebookPageAccessToken { get; set; } = string.Empty;
    public string FacebookPageId2 { get; set; } = string.Empty;
    public string FacebookPageAccessToken2 { get; set; } = string.Empty;

    // Legal
    public string TermsAndConditions { get; set; } = string.Empty;
    public string PrivacyPolicy { get; set; } = string.Empty;

    // App Sharing
    public string AppShareUrl { get; set; } = string.Empty;
    public string AppShareText { get; set; } = string.Empty;
    public string AppStoreUrl { get; set; } = string.Empty;
    public string GooglePlayUrl { get; set; } = string.Empty;

    // Mobile App Version Management & Force Update
    public string MinSupportedMobileVersion { get; set; } = "1.0.0";
    public int MinSupportedMobileBuild { get; set; } = 1;
    public string LatestMobileVersion { get; set; } = "2.9.8";
    public int LatestMobileBuild { get; set; } = 30;
    public bool IsForceUpdateEnabled { get; set; } = false;
    public string ForceUpdateMessage { get; set; } = "يتوفر إصدار جديد وهام من تطبيق خدماوي. يرجى التحديث للمتابعة واستخدام أحدث الميزات.";
}

public class UpdateAppSettingsRequest : AppSettingsDto
{
}
