
namespace Khadamat.Domain.Entities;

public class AppSettings : BaseEntity
{
    public string? ApplicationName { get; set; } = "خدماوي";
    public string? ApplicationNameAr { get; set; } = "خدماوي";
    public string? ApplicationNameEn { get; set; } = "Khadamawi";
    public string? LogoUrl { get; set; } = "";
    
    // APK Settings
    public string? ApkFilename { get; set; } = "خدماوى | Khadamawy.apk";
    public string? ApkIconUrl { get; set; } = "";

    public string? PrimaryColor { get; set; } = "#2563eb";
    public string? SecondaryColor { get; set; } = "#0ea5e9";
    
    // Default Theme for all users (fallback before user picks their own)
    public string? DefaultTheme { get; set; } = "default";
    public string? ContactEmail { get; set; } = "khadamawy@gmail.com";
    public string? ContactPhone { get; set; } = "";
    
    // Contact & Payments (InstaPay, Vodafone Cash, Wallets)
    public string? ContactWhatsApp { get; set; } = "";
    public string? InstaPayNumber { get; set; } = "";
    public string? VodafoneCashNumber { get; set; } = "";
    public string? OtherWalletNumber { get; set; } = "";
    public string? PaymentInstructions { get; set; } = "";

    public bool? IsMaintenanceMode { get; set; } = false;
    public string? WelcomeMessage { get; set; } = "مرحباً بكم في منصة خدماوي";
    
    // Sound Settings (Filenames in wwwroot/audio or similar)
    public bool? EnableAppSounds { get; set; } = true;
    public string? OpenAppSound { get; set; } = "bic_ring1.mp3";
    public string? FindServiceSound { get; set; } = "find_service.mp3";
    public string? OpenDetailsSound { get; set; } = "open_details.mp3";
    public string? MessageReceivedSound { get; set; } = "message_received.mp3";
    public string? NotificationReceivedSound { get; set; } = "notification_received.mp3";
    
    // System Features Control
    public bool? AllowUserRegistration { get; set; } = true;
    public bool? RequireEmailVerification { get; set; } = false;
    public int? MaxServicesPerProvider { get; set; } = 10;
    public int? MaxServiceImages { get; set; } = 3; // الحد الأقصى لصور الخدمة
    public bool? EnableReviewAutoApproval { get; set; } = true;
    public bool? EnableTesterTracking { get; set; } = false;
    public bool? ShowContactNumbers { get; set; } = false;
    public bool? RequireLoginToViewContactNumbers { get; set; } = true;

    // Marketplace Settings
    public int? MarketplaceDefaultListingDays { get; set; } = 30;  // مدة عرض الإعلان الافتراضية بالأيام
    public int? MarketplaceMaxListingsPerUser { get; set; } = 10; // الحد الأقصى للإعلانات لكل مستخدم
    public bool? MarketplaceRequireApproval { get; set; } = true;  // هل يحتاج الإعلان لموافقة
    public bool? MarketplaceAutoExpire { get; set; } = true;        // إنهاء الإعلانات تلقائياً عند انتهاء المدة

    // App Info & Social
    public string? FacebookUrl { get; set; } = "";
    public string? TwitterUrl { get; set; } = "";
    public string? InstagramUrl { get; set; } = "";

    // Facebook Page Auto-Post Settings
    public bool? FacebookAutoPostEnabled { get; set; } = true;
    public string? FacebookPageId { get; set; } = "";
    public string? FacebookPageAccessToken { get; set; } = "";
    public string? FacebookPageId2 { get; set; } = "1379596445238519";
    public string? FacebookPageAccessToken2 { get; set; } = "";
    
    // Legal
    public string? TermsAndConditions { get; set; } = "";
    public string? PrivacyPolicy { get; set; } = "";

    // App Sharing & Store Links
    public string? AppShareUrl { get; set; } = "";
    public string? AppShareText { get; set; } = "";
    public string? AppStoreUrl { get; set; } = "";
    public string? GooglePlayUrl { get; set; } = "";

    // Mobile App Version Management & Force Update
    public string? MinSupportedMobileVersion { get; set; } = "1.0.0";
    public int? MinSupportedMobileBuild { get; set; } = 1;
    public string? LatestMobileVersion { get; set; } = "3.0.3";
    public int? LatestMobileBuild { get; set; } = 35;
    public bool? IsForceUpdateEnabled { get; set; } = false;
    public string? ForceUpdateMessage { get; set; } = "يتوفر إصدار جديد وهام من تطبيق خدماوي. يرجى التحديث للمتابعة واستخدام أحدث الميزات.";
}
