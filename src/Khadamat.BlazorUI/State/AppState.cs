using System;
using Khadamat.BlazorUI.Helpers;

namespace Khadamat.BlazorUI.State;

public class AppState
{
    private bool _isLoading;
    public bool IsLoading
    {
        get => _isLoading;
        set { if (_isLoading != value) { _isLoading = value; NotifyStateChanged(); } }
    }

    private string? _userToken;
    public string? UserToken 
    { 
        get => _userToken; 
        set { _userToken = value; NotifyStateChanged(); } 
    }

    public bool IsLoggedIn => !string.IsNullOrEmpty(_userToken) || !string.IsNullOrEmpty(_userId);

    private string _userName = string.Empty;
    public string UserName 
    { 
        get => _userName; 
        set { if (_userName != value) { _userName = value; NotifyStateChanged(); } } 
    }

    private string _userRole = string.Empty;
    public string UserRole 
    { 
        get => _userRole; 
        set { if (_userRole != value) { _userRole = value; NotifyStateChanged(); } } 
    }

    public bool IsAdmin => _userRole == "SystemAdmin" || _userRole == "SuperAdmin" || _userRole == "Admin" || _userRole == "مدير خارق" || _userRole == "مدير نظام";
    public bool IsSuperAdmin => _userRole == "SuperAdmin" || _userRole == "مدير خارق";

    public enum UserAppMode
    {
        Admin,
        Provider,
        Client
    }

    private UserAppMode _activeMode = UserAppMode.Admin;
    public UserAppMode ActiveMode
    {
        get
        {
            if (IsAdmin)
            {
                return _activeMode;
            }
            if (IsProvider)
            {
                return _isProviderMode ? UserAppMode.Provider : UserAppMode.Client;
            }
            return UserAppMode.Client;
        }
        set
        {
            if (_activeMode != value)
            {
                _activeMode = value;
                _isProviderMode = (value == UserAppMode.Provider);
                NotifyStateChanged();
            }
        }
    }

    public bool IsAdminMode => IsAdmin && ActiveMode == UserAppMode.Admin;
    public bool IsClientMode => ActiveMode == UserAppMode.Client;

    private string _userId = string.Empty;
    public string UserId 
    { 
        get => _userId; 
        set { if (_userId != value) { _userId = value; NotifyStateChanged(); } } 
    }
    
    private string _userImageUrl = string.Empty;
    public string UserImageUrl 
    { 
        get => string.IsNullOrEmpty(_userImageUrl) ? DefaultImages.DefaultAvatar : _userImageUrl;
        set { if (_userImageUrl != value) { _userImageUrl = value; NotifyStateChanged(); } }
    }

    private bool _isProvider;
    public bool IsProvider 
    { 
        get => _isProvider; 
        set { if (_isProvider != value) { _isProvider = value; NotifyStateChanged(); } } 
    }

    private bool _userExplicitlySwitchedMode = false;
    public bool UserExplicitlySwitchedMode => _userExplicitlySwitchedMode;

    private bool _isProviderMode;
    public bool IsProviderMode 
    { 
        get => ActiveMode == UserAppMode.Provider; 
        set 
        { 
            if (IsAdmin)
            {
                _activeMode = value ? UserAppMode.Provider : UserAppMode.Admin;
                _isProviderMode = value;
                NotifyStateChanged();
            }
            else
            {
                if (_isProviderMode != value) 
                { 
                    _isProviderMode = value; 
                    NotifyStateChanged(); 
                } 
            }
        } 
    }

    public void SwitchMode(UserAppMode mode)
    {
        _userExplicitlySwitchedMode = true;
        _activeMode = mode;
        _isProviderMode = (mode == UserAppMode.Provider);
        NotifyStateChanged();
    }

    public void ToggleProviderModeByUser()
    {
        _userExplicitlySwitchedMode = true;
        if (IsAdmin)
        {
            var nextMode = ActiveMode switch
            {
                UserAppMode.Admin => UserAppMode.Provider,
                UserAppMode.Provider => UserAppMode.Client,
                _ => UserAppMode.Admin
            };
            SwitchMode(nextMode);
        }
        else
        {
            IsProviderMode = !IsProviderMode;
        }
    }

    public void SetProviderModeByUser(bool isProviderMode)
    {
        _userExplicitlySwitchedMode = true;
        if (IsAdmin)
        {
            SwitchMode(isProviderMode ? UserAppMode.Provider : UserAppMode.Admin);
        }
        else
        {
            IsProviderMode = isProviderMode;
        }
    }
    
    private int _notificationCount = 0;
    public int NotificationCount 
    { 
        get => _notificationCount; 
        set { _notificationCount = value; NotifyStateChanged(); } 
    }
    public bool HasUnreadNotifications 
    { 
        get => _notificationCount > 0; 
        set { if (!value) _notificationCount = 0; NotifyStateChanged(); } 
    }
    public bool HasUnreadMessages { get; set; }

    // Global Settings
    public string AppName { get; set; } = "خدماوي";
    public string AppNameAr { get; set; } = "خدماوي";
    public string AppNameEn { get; set; } = "Khadamawy";
    public string AppLogo { get; set; } = "/images/logo.png";
    public string LogoUrl => !string.IsNullOrWhiteSpace(AppLogo) ? GetAbsoluteUrl(AppLogo) : "/images/logo.png";
    public string PrimaryColor { get; set; } = "#2563eb";
    public string SecondaryColor { get; set; } = "#0ea5e9";
    public string DefaultTheme { get; set; } = "default";

    // App Sharing Settings
    public string AppShareUrl { get; set; } = "https://play.google.com/store/apps/details?id=com.nassar84.khadamawy";
    public string AppShareText { get; set; } = "📲 تطبيق خدماوي — كل خدماتك في مكان واحد!\nتواصل مع أفضل الحرفيين والمهنيين بكل سهولة وأمان.\n\n🔗 حمل التطبيق الآن:";
    public string AppStoreUrl { get; set; } = "";
    public string GooglePlayUrl { get; set; } = "https://play.google.com/store/apps/details?id=com.nassar84.khadamawy";
    public string FacebookUrl { get; set; } = "https://www.facebook.com/1449319534921261";

    // Contact Visibility Controls
    public bool ShowContactNumbers { get; set; } = false;
    public bool RequireLoginToViewContactNumbers { get; set; } = true;

    // Contact Information
    public string ContactEmail { get; set; } = "khadamawy@gmail.com";
    public string ContactPhone { get; set; } = "201065016032";
    public string ContactWhatsApp { get; set; } = "201065016032";

    // Admin Badges
    private int _pendingApprovalsCount;
    public int PendingApprovalsCount
    {
        get => _pendingApprovalsCount;
        set { _pendingApprovalsCount = value; NotifyStateChanged(); }
    }

    // Sound Settings
    public bool EnableAppSounds { get; set; } = true;
    public string? OpenAppSound { get; set; }
    public string? FindServiceSound { get; set; }
    public string? OpenDetailsSound { get; set; }
    public string? MessageReceivedSound { get; set; }
    public string? NotificationReceivedSound { get; set; }
   // UI State
    public bool IsSidebarOpen { get; set; }
    private bool _isMobileApp;
    public bool IsMobileApp 
    { 
        get => _isMobileApp; 
        set { if (_isMobileApp != value) { _isMobileApp = value; NotifyStateChanged(); } } 
    }

    private bool _isNativeApp;
    public bool IsNativeApp 
    { 
        get => _isNativeApp; 
        set { if (_isNativeApp != value) { _isNativeApp = value; NotifyStateChanged(); } } 
    }
    
    // Profile Information
    public int? CityId { get; set; }
    public int? GovernorateId { get; set; }
    public string? PhoneNumber { get; set; }
    
    public bool IsProfileComplete => CityId.HasValue && !string.IsNullOrEmpty(PhoneNumber);
    
    // Theme State
    private string _currentTheme = "default";
    public string CurrentTheme 
    {
        get => _currentTheme;
        private set 
        {
            if (_currentTheme != value)
            {
                _currentTheme = value;
                NotifyStateChanged();
            }
        }
    }

    public void SetTheme(string themeName) => CurrentTheme = themeName;

    public void UpdateUserStatus(string userName, string userRole, bool isProvider, string imageUrl, string userId = "")
    {
        UserName = userName;
        UserRole = userRole;
        IsProvider = isProvider;
        UserImageUrl = imageUrl;
        UserId = userId;

        // Default to provider mode for service providers unless user explicitly switched
        if (isProvider && !IsAdmin && !_userExplicitlySwitchedMode)
        {
            _isProviderMode = true;
        }

        NotifyStateChanged();
    }

    public void ClearUserState()
    {
        _userToken = null;
        _userId = string.Empty;
        _userName = string.Empty;
        _userRole = string.Empty;
        _userImageUrl = string.Empty;
        _isProvider = false;
        _isProviderMode = false;
        _activeMode = UserAppMode.Admin;
        _userExplicitlySwitchedMode = false;
        CityId = null;
        GovernorateId = null;
        PhoneNumber = null;
        FavoriteServiceIds.Clear();
        _pendingApprovalsCount = 0;
        _notificationCount = 0;
        HasUnreadMessages = false;
        NotifyStateChanged();
    }

    public void SetIsProvider(bool isProvider)
    {
        if (IsProvider != isProvider)
        {
            IsProvider = isProvider;
            if (isProvider && !IsAdmin && !_userExplicitlySwitchedMode)
            {
                _isProviderMode = true;
            }
            NotifyStateChanged();
        }
    }

    public bool IsAuthenticated => !string.IsNullOrEmpty(_userToken);

    // Favorites State
    public HashSet<int> FavoriteServiceIds { get; set; } = new();
    public bool IsServiceFavorite(int serviceId) => FavoriteServiceIds.Contains(serviceId);
    public void SetServiceFavorite(int serviceId, bool isFavorite)
    {
        if (isFavorite) FavoriteServiceIds.Add(serviceId);
        else FavoriteServiceIds.Remove(serviceId);
        NotifyStateChanged();
    }

    public string GetAbsoluteUrl(string? path)
    {
        if (string.IsNullOrEmpty(path)) return "/";
        if (path.StartsWith("http") || path.StartsWith("data:")) return path;
        
        // Return relative path. The browser will resolve it against the site origin.
        return path.StartsWith("/") ? path : $"/{path}";
    }

    public event Action? OnChange;

    public void TriggerStateChanged() => OnChange?.Invoke();

    private void NotifyStateChanged() => OnChange?.Invoke();
}
