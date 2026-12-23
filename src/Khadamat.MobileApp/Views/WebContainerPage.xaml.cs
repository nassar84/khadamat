using Microsoft.Maui.Networking;
using Microsoft.Maui.Controls;
using System;
using System.Threading.Tasks;
using Khadamat.MobileApp.Security;
using Khadamat.MobileApp.Helpers;
using Khadamat.MobileApp.Views.Popups;
using Khadamat.Domain.Common;

namespace Khadamat.MobileApp.Views;

[QueryProperty(nameof(DeepLinkRoute), "route")]
public partial class WebContainerPage : ContentPage, IQueryAttributable
{
    private string _deepLinkRoute = "";

    public string DeepLinkRoute
    {
        get => _deepLinkRoute;
        set
        {
            if (_deepLinkRoute != value)
            {
                _deepLinkRoute = value;
                // If the parameter is changed while the page is already there, force a load
                if (MainWebView != null) LoadContent(true);
            }
        }
    }

    public void SetRouteSilently(string route)
    {
        _deepLinkRoute = route;
    }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("route", out var r) && r != null)
        {
            DeepLinkRoute = r.ToString() ?? "";
        }
        else
        {
            _deepLinkRoute = "";
        }
    }

    protected string _route = string.Empty;

    public WebContainerPage()
    {
        InitializeComponent();
        try
        {
            MainWebView.UserAgent = (MainWebView.UserAgent ?? "") + " KhadamatNativeApp/1.2";
            Connectivity.Current.ConnectivityChanged += Current_ConnectivityChanged;
        }
        catch { }
    }

    private void Current_ConnectivityChanged(object? sender, ConnectivityChangedEventArgs e)
    {
        if (e.NetworkAccess == NetworkAccess.Internet)
        {
            MainThread.BeginInvokeOnMainThread(() =>
            {
                if (OfflineOverlay != null && OfflineOverlay.IsVisible)
                {
                    ShowOfflineState(false);
                    LoadContent(true);
                }
            });
        }
    }

    private string? _currentUrl;

    public void RefreshWebView()
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            if (MainWebView != null)
            {
                Console.WriteLine("ANTIGRAVITY_LOG: Performing WebView Reload");
                // Option 1: Native Reload
                MainWebView.Reload();

                // Option 2: Fallback if Reload fails (re-assign source)
                if (!string.IsNullOrEmpty(_currentUrl))
                {
                    MainWebView.Source = new UrlWebViewSource { Url = _currentUrl };
                }
            }
        });
    }

    public async Task ForceLogoutInWebView()
    {
        try
        {
            if (MainWebView != null)
            {
                Console.WriteLine("ANTIGRAVITY_LOG: Clearing Auth state in WebView via JS injection");
                // Clear tokens from localStorage
                await MainWebView.EvaluateJavaScriptAsync("(function() { localStorage.removeItem('authToken'); localStorage.removeItem('refreshToken'); localStorage.removeItem('is_authenticated'); sessionStorage.clear(); })();");
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"ANTIGRAVITY_LOG: Error in ForceLogoutInWebView JS: {ex.Message}");
        }
    }

    public async Task NavigateToInternalRoute(string route)
    {
        try
        {
            if (MainWebView != null)
            {
                Console.WriteLine($"ANTIGRAVITY_LOG: Injecting JS to navigate to '{route}'");
                await MainWebView.EvaluateJavaScriptAsync($@"
                    (function() {{
                        const newUrl = '/{route.TrimStart('/')}';
                        if (window.Blazor) {{
                            // Let the Blazor router take over without reloading
                            history.pushState(null, '', newUrl);
                            window.dispatchEvent(new Event('popstate'));
                        }} else {{
                            window.location.href = newUrl;
                        }}
                    }})();
                ");
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"ANTIGRAVITY_LOG: Error navigating internal route JS: {ex.Message}");
        }
    }

    public WebContainerPage(string route) : this()
    {
        _route = route;
    }

    protected override void OnNavigatedTo(NavigatedToEventArgs args)
    {
        Console.WriteLine("ANTIGRAVITY_LOG: WebContainerPage OnNavigatedTo started");
        base.OnNavigatedTo(args);
        // Always sync BottomNav auth state when any page becomes visible.
        // This fixes the case where login happened on ProfileTab but HomePage's BottomNav wasn't notified.
        BottomNav.RefreshAuthState();
        LoadContent(true); // Force reload when navigating to a page to ensure latest auth state
    }

    public void ReturnToRoot()
    {
        // Reset route to its original base route and reload
        DeepLinkRoute = "";
        LoadContent(true);
    }

    private void LoadContent(bool force = false)
    {
        // 1. Resolve base url from preferences or configuration with solid fallback
        string baseUrl = Microsoft.Maui.Storage.Preferences.Default.Get("WebAppBaseUrl", "https://khadamawy.eis-dev.com/");
        if (string.IsNullOrWhiteSpace(baseUrl)) baseUrl = "https://khadamawy.eis-dev.com/";
        if (!baseUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase)) baseUrl = "https://" + baseUrl.TrimStart('/');

        string apiBaseUrl = Microsoft.Maui.Storage.Preferences.Default.Get("ApiBaseUrl", "https://khadamawy.eis-dev.com/");
        if (string.IsNullOrWhiteSpace(apiBaseUrl)) apiBaseUrl = "https://khadamawy.eis-dev.com/";
        if (!apiBaseUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase)) apiBaseUrl = "https://" + apiBaseUrl.TrimStart('/');
        
        string routePart = !string.IsNullOrEmpty(DeepLinkRoute) ? DeepLinkRoute : (_route ?? "").TrimStart('/');

        string finalUrl = baseUrl.TrimEnd('/') + "/";

        // Cache-busting: use app version string to invalidate WebView cache after updates
        // This prevents old cached Blazor JS/WASM files from causing startup crashes
        string appVersion = Microsoft.Maui.ApplicationModel.AppInfo.VersionString.Replace(".", "");
        finalUrl += "?_v=" + appVersion;

        // Use redirect parameter to avoid 404s on standalone WASM hosts
        if (!string.IsNullOrEmpty(routePart))
        {
            finalUrl += "&redirect=" + Uri.EscapeDataString(routePart);
        }

        // Append nativeapp=1 to inform the Blazor side to hide website bars
        finalUrl += "&nativeapp=1";
        
        // Append API URL to ensure synchronization
        finalUrl += "&api_url=" + Uri.EscapeDataString(apiBaseUrl.TrimEnd('/') + "/");

        LoadUrl(finalUrl, force);
    }

    private void LoadUrl(string url, bool force = false)
    {
        if (Connectivity.Current.NetworkAccess != NetworkAccess.Internet)
        {
            ShowOfflineState(true);
            return;
        }

        ShowOfflineState(false);

        // Add theme parameter if exists in preferences
        string savedTheme = Microsoft.Maui.Storage.Preferences.Default.Get("AppTheme", "default");
        if (!url.Contains("theme="))
        {
            url += url.Contains("?") ? $"&theme={savedTheme}" : $"?theme={savedTheme}";
        }

        // Prevent reload if already on the same URL (especially for Home root)
        if (!force && MainWebView.Source is UrlWebViewSource current && current.Url == url)
        {
            Console.WriteLine($"ANTIGRAVITY_LOG: WebView already at target URL: {url}. Skipping reload.");
            return;
        }

        _currentUrl = url;
        
        // Save the base part for image loading in other components
        try 
        {
            var uri = new Uri(url);
            var basePart = uri.GetLeftPart(UriPartial.Authority);
            Microsoft.Maui.Storage.Preferences.Default.Set("WebAppBaseUrl", basePart);
        }
        catch { }

        Console.WriteLine($"ANTIGRAVITY_LOG: WebView loading URL: {url}");
        LoadingOverlay.IsVisible = true;
        MainWebView.Source = new UrlWebViewSource { Url = url };

        // Safeguard: auto-hide loading overlay after 10 seconds if navigation finishes silently
        _ = Task.Run(async () =>
        {
            await Task.Delay(10000);
            MainThread.BeginInvokeOnMainThread(() =>
            {
                if (LoadingOverlay != null && LoadingOverlay.IsVisible)
                {
                    LoadingOverlay.IsVisible = false;
                }
            });
        });
    }

    public async Task ApplyThemeToWebView(string theme)
    {
        try
        {
            if (MainWebView != null && !string.IsNullOrEmpty(theme))
            {
                // Inject into sessionStorage and call the body theme helper defined in index.html
                await MainWebView.EvaluateJavaScriptAsync($"(function() {{ sessionStorage.setItem('theme', '{theme}'); if (window.setBodyTheme) {{ window.setBodyTheme('{theme}'); }} else {{ document.body.setAttribute('data-theme', '{theme}'); }} }})();");
                Console.WriteLine($"ANTIGRAVITY_LOG: Theme '{theme}' injected into WebView");
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"ANTIGRAVITY_LOG: Error applying theme JS: {ex.Message}");
        }
    }

    private void ShowOfflineState(bool isOffline)
    {
        OfflineOverlay.IsVisible = isOffline;
        MainWebView.IsVisible = !isOffline;
    }

    private async void RetryButton_Clicked(object sender, EventArgs e)
    {
        if (RetryBtn != null)
        {
            RetryBtn.IsEnabled = false;
            RetryBtn.Text = "جاري التحقق من الاتصال...";
        }

        await Task.Delay(400);

        if (Connectivity.Current.NetworkAccess != NetworkAccess.Internet)
        {
            if (RetryBtn != null)
            {
                RetryBtn.IsEnabled = true;
                RetryBtn.Text = "إعادة المحاولة ↻";
            }

            await KhadamatDialogHelper.ShowAlertAsync(
                "لا يوجد اتصال بالإنترنت",
                "تعذر الاتصال بالخادم. يرجى تفعيل الواي فاي أو بيانات الهاتف والتأكد من توفر الإنترنت ثم المحاولة مجدداً.",
                "حسنًا",
                MobileDialogType.Warning,
                this);
            return;
        }

        ShowOfflineState(false);
        LoadContent(true);

        if (RetryBtn != null)
        {
            RetryBtn.IsEnabled = true;
            RetryBtn.Text = "إعادة المحاولة ↻";
        }
    }

    private async void ChangeUrl_Tapped(object sender, EventArgs e)
    {
        string currentUrl = Microsoft.Maui.Storage.Preferences.Default.Get("WebAppBaseUrl", "http://10.0.2.2:5144/");
        string result = await DisplayPromptAsync("إعدادات الاتصال", "أدخل رابط السيرفر (API Base URL):", "حفظ", "إلغاء", "https://...", initialValue: currentUrl);
        
        if (!string.IsNullOrWhiteSpace(result))
        {
            if (!result.EndsWith("/")) result += "/";
            Microsoft.Maui.Storage.Preferences.Default.Set("WebAppBaseUrl", result);
            LoadContent(true);
        }
    }


    private async void MainWebView_Navigating(object sender, WebNavigatingEventArgs e)
    {
        var url = e.Url;

        // Catch native share requests
        if (url.StartsWith("khadamat://share", StringComparison.OrdinalIgnoreCase))
        {
            e.Cancel = true;
            try
            {
                string title = "مشاركة خدمة";
                string text = "";
                string imageUrl = "";
                string shareUrl = "";

                int qIdx = url.IndexOf('?');
                if (qIdx != -1)
                {
                    var queryString = url.Substring(qIdx + 1);
                    var pairs = queryString.Split('&');
                    foreach (var pair in pairs)
                    {
                        var kv = pair.Split(new[] { '=' }, 2);
                        if (kv.Length >= 2)
                        {
                            var key = Uri.UnescapeDataString(kv[0]);
                            var val = Uri.UnescapeDataString(kv[1]);
                            if (key.Equals("title", StringComparison.OrdinalIgnoreCase)) title = val;
                            else if (key.Equals("text", StringComparison.OrdinalIgnoreCase)) text = val;
                            else if (key.Equals("image", StringComparison.OrdinalIgnoreCase) || key.Equals("imageUrl", StringComparison.OrdinalIgnoreCase)) imageUrl = val;
                            else if (key.Equals("url", StringComparison.OrdinalIgnoreCase) || key.Equals("shareUrl", StringComparison.OrdinalIgnoreCase)) shareUrl = val;
                        }
                    }
                }

                // If text is present, use it directly (never duplicate shareUrl at the end)
                bool hasExplicitText = !string.IsNullOrWhiteSpace(text);
                if (!hasExplicitText && !string.IsNullOrEmpty(shareUrl))
                {
                    text = shareUrl;
                }

                // If text already contains the URL or formatted text, do not set Uri separately to prevent Android ShareSheet duplicating it
                string? requestUri = hasExplicitText ? null : shareUrl;

                MainThread.BeginInvokeOnMainThread(async () =>
                {
                    try
                    {
                        if (!string.IsNullOrEmpty(imageUrl))
                        {
                            var shareService = new Khadamat.MobileApp.Services.ShareService();
                            await shareService.ShareImageWithTextAsync(imageUrl, text, title);
                        }
                        else
                        {
                            await Microsoft.Maui.ApplicationModel.DataTransfer.Share.Default.RequestAsync(
                                new Microsoft.Maui.ApplicationModel.DataTransfer.ShareTextRequest
                                {
                                    Title = title,
                                    Subject = title,
                                    Text = text,
                                    Uri = requestUri
                                });
                        }
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"ANTIGRAVITY_LOG: Share Request Error: {ex.Message}");
                    }
                });
            }
            catch (Exception ex)
            {
                Console.WriteLine($"ANTIGRAVITY_LOG: Error parsing share URL: {ex.Message}");
            }
            return;
        }

        // Catch native openurl requests for external applications
        if (url.StartsWith("khadamat://openurl", StringComparison.OrdinalIgnoreCase))
        {
            e.Cancel = true;
            try
            {
                string target = "";
                int idx = url.IndexOf("url=", StringComparison.OrdinalIgnoreCase);
                if (idx != -1)
                {
                    target = Uri.UnescapeDataString(url.Substring(idx + 4));
                }

                if (!string.IsNullOrEmpty(target))
                {
                    MainThread.BeginInvokeOnMainThread(async () =>
                    {
                        try
                        {
                            // If target is Facebook sharer or social sharer, open in SystemPreferred (Custom Tabs)
                            // so Android does not route to native Facebook app which fails to parse sharer.php!
                            if (target.Contains("facebook.com/sharer") || 
                                target.Contains("twitter.com/intent"))
                            {
                                await Microsoft.Maui.ApplicationModel.Browser.Default.OpenAsync(
                                    new Uri(target), 
                                    Microsoft.Maui.ApplicationModel.BrowserLaunchMode.SystemPreferred);
                            }
                            else if (target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || 
                                     target.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                            {
                                await Microsoft.Maui.ApplicationModel.Browser.Default.OpenAsync(
                                    new Uri(target), 
                                    Microsoft.Maui.ApplicationModel.BrowserLaunchMode.External);
                            }
                            else
                            {
                                await Microsoft.Maui.ApplicationModel.Launcher.Default.OpenAsync(new Uri(target));
                            }
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"ANTIGRAVITY_LOG: OpenURL Error: {ex.Message}");
                            // Fallback if specific app scheme fails
                            try
                            {
                                if (target.StartsWith("whatsapp://send?text=", StringComparison.OrdinalIgnoreCase))
                                {
                                    var textPart = target.Substring("whatsapp://send?text=".Length);
                                    await Microsoft.Maui.ApplicationModel.Browser.Default.OpenAsync(
                                        new Uri($"https://api.whatsapp.com/send?text={textPart}"), 
                                        Microsoft.Maui.ApplicationModel.BrowserLaunchMode.External);
                                }
                                else if (target.StartsWith("tg://msg_url?", StringComparison.OrdinalIgnoreCase))
                                {
                                    var queryPart = target.Substring("tg://msg_url?".Length);
                                    await Microsoft.Maui.ApplicationModel.Browser.Default.OpenAsync(
                                        new Uri($"https://t.me/share/url?{queryPart}"), 
                                        Microsoft.Maui.ApplicationModel.BrowserLaunchMode.External);
                                }
                                else
                                {
                                    await Microsoft.Maui.ApplicationModel.Launcher.Default.OpenAsync(new Uri(target));
                                }
                            }
                            catch (Exception fbEx)
                            {
                                Console.WriteLine($"ANTIGRAVITY_LOG: OpenURL Fallback Error: {fbEx.Message}");
                            }
                        }
                    });
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"ANTIGRAVITY_LOG: Error parsing openurl: {ex.Message}");
            }
            return;
        }

        // Catch social login / external login requests to trigger native WebAuthenticator
        if (url.Contains("/v1/auth/external-login"))
        {
            e.Cancel = true;
            string provider = "Google";
            string currentBase = "";
            try
            {
                var uri = new Uri(url);
                var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
                provider = query["provider"] ?? "Google";
                currentBase = uri.GetLeftPart(UriPartial.Authority);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"ANTIGRAVITY_LOG: Error parsing provider: {ex.Message}");
            }

            MainThread.BeginInvokeOnMainThread(async () =>
            {
                await HandleNativeExternalLogin(provider, currentBase);
            });
            return;
        }

        // Catch internal history routing sync
        if (url.StartsWith("khadamat://routechange"))
        {
            e.Cancel = true;
            try {
                var uri = new Uri(url);
                var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
                var path = (query["path"] ?? "").ToLower().Trim('/');
                
                if (Shell.Current.BindingContext is ViewModels.ShellViewModel vm)
                {
                    MainThread.BeginInvokeOnMainThread(() => {
                        if (path.Contains("marketplace")) vm.CurrentTab = "marketplace";
                        else if (path.Contains("feed")) vm.CurrentTab = "feed";
                        else if (path.Contains("favorites") || path.Contains("my-services") || path.Contains("provider/services")) vm.CurrentTab = "favorites";
                        else if (path.Contains("messages")) vm.CurrentTab = "messages";
                        else if (path.Contains("profile") || path.Contains("login") || path.Contains("register")) vm.CurrentTab = "profile";
                        else if (path.Contains("notification")) vm.UnreadNotificationsCount = 0;
                        else if (path == "" || path.Contains("home")) vm.CurrentTab = "home";
                    });
                }
            } catch {}
            LoadingOverlay.IsVisible = false;
            return;
        }

        // Catch notification count sync from webview
        if (url.StartsWith("khadamat://notifications"))
        {
            e.Cancel = true;
            try {
                var uri = new Uri(url);
                var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
                var countStr = query["count"];
                if (int.TryParse(countStr, out int count) && Shell.Current.BindingContext is ViewModels.ShellViewModel vm)
                {
                    MainThread.BeginInvokeOnMainThread(() => {
                        vm.UnreadNotificationsCount = Math.Max(0, count);
                    });
                }
            } catch {}
            return;
        }



        // (The show loading moved down to after the interception checks)

        if (url.StartsWith("khadamat://auth/"))
        {
            e.Cancel = true;
            bool isSuccess = url.Contains("auth_success");
            bool isSync = url.Contains("auth_sync");

            if (isSuccess || isSync)
            {
                if (Shell.Current.BindingContext is ViewModels.ShellViewModel vm)
                {
                    string name = "مستخدم";
                    string image = "profile_icon.png";
                    string? token = null;
                    bool isAdmin = false;
                    bool isSuperAdmin = false;
                    bool isProvider = false;

                    // Parse data if available in query params
                    try
                    {
                        var uri = new Uri(url.Replace("khadamat://auth/", "http://localhost/").Replace("auth_success", "auth").Replace("auth_sync", "auth"));
                        var query = System.Web.HttpUtility.ParseQueryString(uri.Query);

                        string? data = query["data"];
                        if (!string.IsNullOrEmpty(data))
                        {
                            var parts = data.Split('&');
                            foreach (var part in parts)
                            {
                                var firstEqual = part.IndexOf('=');
                                if (firstEqual > 0)
                                {
                                    var key = part.Substring(0, firstEqual).ToLower();
                                    var val = part.Substring(firstEqual + 1);

                                    if (key == "name") name = Uri.UnescapeDataString(val);
                                    else if (key == "image") image = Uri.UnescapeDataString(val);
                                    else if (key == "token") token = Uri.UnescapeDataString(val);
                                    else if (key == "is_admin") isAdmin = val.Equals("true", StringComparison.OrdinalIgnoreCase);
                                    else if (key == "is_super_admin") isSuperAdmin = val.Equals("true", StringComparison.OrdinalIgnoreCase);
                                    else if (key == "is_provider") isProvider = val.Equals("true", StringComparison.OrdinalIgnoreCase);
                                }
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"ANTIGRAVITY_LOG: Error parsing auth data: {ex.Message}");
                    }

                    if (!string.IsNullOrEmpty(token))
                    {
                        _ = Task.Run(async () => {
                            try { await Microsoft.Maui.Storage.SecureStorage.SetAsync("authToken", token); } catch { }
                        });
                    }

                    vm.SetAuthenticated(true, name, image, isAdmin, isProvider, isSuperAdmin);

                    // Sync native bottom nav auth state
                    MainThread.BeginInvokeOnMainThread(() => BottomNav.RefreshAuthState());

                    // ONLY navigate to Home if it's a real login (auth_success), NOT for daily sync (auth_sync)
                    if (isSuccess)
                    {
                        MainThread.BeginInvokeOnMainThread(async () => {
                            string target = (isProvider && !isAdmin) ? "//Provider_Dashboard" : "//Client_Home";
                            try { await Shell.Current.GoToAsync(target); } catch { }
                        });
                    }
                }
            }
            else if (url.Contains("auth_logout"))
            {
                _ = Task.Run(() => {
                    try { 
                        Microsoft.Maui.Storage.SecureStorage.Remove("authToken"); 
                        Microsoft.Maui.Storage.SecureStorage.Remove("refreshToken"); 
                    } catch { }
                });

                if (Shell.Current.BindingContext is ViewModels.ShellViewModel vm)
                {
                    vm.SetAuthenticated(false);
                    MainThread.BeginInvokeOnMainThread(async () => {
                        BottomNav.RefreshAuthState();
                        try { await Shell.Current.GoToAsync("//Guest_Home"); } catch { }
                    });
                }
            }
            return;
        }

        // Smart Navigation Interception
        if (url.StartsWith("tel:"))
        {
            e.Cancel = true;
            if (Microsoft.Maui.ApplicationModel.Communication.PhoneDialer.Default.IsSupported)
                Microsoft.Maui.ApplicationModel.Communication.PhoneDialer.Default.Open(PhoneNumberHelper.NormalizeForCall(url.Replace("tel:", "")));
            return;
        }

        if (url.StartsWith("mailto:"))
        {
            e.Cancel = true;
            await Microsoft.Maui.ApplicationModel.Launcher.Default.OpenAsync(new Uri(url));
            return;
        }

        if (url.StartsWith("maps:") || url.Contains("google.com/maps"))
        {
            e.Cancel = true;
            await Microsoft.Maui.ApplicationModel.Launcher.Default.OpenAsync(new Uri(url));
            return;
        }

        if (url.StartsWith("khadamat://pick_contact", StringComparison.OrdinalIgnoreCase))
        {
            e.Cancel = true;
            MainThread.BeginInvokeOnMainThread(async () =>
            {
                try
                {
                    var status = await Permissions.CheckStatusAsync<Permissions.ContactsRead>();
                    if (status != PermissionStatus.Granted)
                    {
                        status = await Permissions.RequestAsync<Permissions.ContactsRead>();
                    }

                    var contact = await Microsoft.Maui.ApplicationModel.Communication.Contacts.Default.PickContactAsync();
                    if (contact != null)
                    {
                        var name = contact.DisplayName ?? $"{contact.GivenName} {contact.FamilyName}".Trim();
                        var phone = contact.Phones?.FirstOrDefault()?.PhoneNumber ?? "";
                        var jsCode = $"window.dispatchEvent(new CustomEvent('native_contact_picked', {{ detail: {{ name: '{name.Replace("'", "\\'")}', phone: '{phone.Replace("'", "\\'")}' }} }}));";
                        await MainWebView.EvaluateJavaScriptAsync(jsCode);
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[MAUI] Pick contact error: {ex.Message}");
                }
            });
            return;
        }

        if (url.StartsWith("khadamat://sync_contacts", StringComparison.OrdinalIgnoreCase))
        {
            e.Cancel = true;
            _ = Task.Run(async () =>
            {
                try
                {
                    var syncService = Microsoft.Maui.Controls.Application.Current?.Handler?.MauiContext?.Services
                        .GetService<Khadamat.Shared.Interfaces.IContactSyncService>();
                    if (syncService == null)
                    {
                        MainThread.BeginInvokeOnMainThread(async () =>
                            await MainWebView.EvaluateJavaScriptAsync("window.dispatchEvent(new CustomEvent('native_contacts_synced', { detail: { added: 0, skipped: 0, failed: 0, permissionDenied: false, errorMessage: 'خدمة المزامنة غير متاحة' } }));"));
                        return;
                    }

                    var res = await syncService.SyncAllServicesAsync(requestPermissionIfNeeded: true);
                    var err = (res.ErrorMessage ?? "").Replace("\\", "\\\\").Replace("'", "\\'");
                    var jsCode = $"window.dispatchEvent(new CustomEvent('native_contacts_synced', {{ detail: {{ added: {res.AddedCount}, skipped: {res.SkippedCount}, failed: {res.FailedCount}, permissionDenied: {(res.PermissionDenied ? "true" : "false")}, errorMessage: '{err}' }} }}));";
                    MainThread.BeginInvokeOnMainThread(async () =>
                        await MainWebView.EvaluateJavaScriptAsync(jsCode));
                }
                catch (Exception ex)
                {
                    var err = ex.Message.Replace("\\", "\\\\").Replace("'", "\\'");
                    MainThread.BeginInvokeOnMainThread(async () =>
                        await MainWebView.EvaluateJavaScriptAsync($"window.dispatchEvent(new CustomEvent('native_contacts_synced', {{ detail: {{ added: 0, skipped: 0, failed: 0, permissionDenied: false, errorMessage: '{err}' }} }}));"));
                }
            });
            return;
        }

        if (url.StartsWith("khadamat://save_vcf", StringComparison.OrdinalIgnoreCase))
        {
            e.Cancel = true;
            MainThread.BeginInvokeOnMainThread(async () =>
            {
                try
                {
                    var raw = await MainWebView.EvaluateJavaScriptAsync("window.__pendingVcfContent || ''");
                    var vcf = string.IsNullOrEmpty(raw) ? "" : System.Text.Json.JsonSerializer.Deserialize<string>(raw) ?? "";
                    if (!string.IsNullOrWhiteSpace(vcf))
                    {
                        var filePath = Path.Combine(FileSystem.CacheDirectory, "khadamawy_services.vcf");
                        await File.WriteAllTextAsync(filePath, vcf, System.Text.Encoding.UTF8);
                        await Launcher.Default.OpenAsync(new OpenFileRequest("جهات اتصال خدماوي", new ReadOnlyFile(filePath, "text/vcard")));
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[MAUI] Save VCF error: {ex.Message}");
                }
            });
            return;
        }

        // Intercept external social sharing and application links
        if (url.StartsWith("whatsapp:", StringComparison.OrdinalIgnoreCase) ||
            url.StartsWith("tg:", StringComparison.OrdinalIgnoreCase) ||
            url.StartsWith("fb:", StringComparison.OrdinalIgnoreCase) ||
            url.StartsWith("market:", StringComparison.OrdinalIgnoreCase) ||
            url.Contains("wa.me") ||
            url.Contains("api.whatsapp.com") ||
            url.Contains("facebook.com/sharer") ||
            (url.Contains("facebook.com/", StringComparison.OrdinalIgnoreCase) && !url.Contains("dialog/oauth", StringComparison.OrdinalIgnoreCase) && !url.Contains("/login", StringComparison.OrdinalIgnoreCase)) ||
            url.Contains("t.me/share") ||
            url.Contains("play.google.com/store"))
        {
            e.Cancel = true;
            MainThread.BeginInvokeOnMainThread(async () =>
            {
                try
                {
                    if (url.Contains("facebook.com/sharer"))
                    {
                        await Microsoft.Maui.ApplicationModel.Browser.Default.OpenAsync(
                            new Uri(url), 
                            Microsoft.Maui.ApplicationModel.BrowserLaunchMode.SystemPreferred);
                        return;
                    }

                    string target = url;
                    if (target.Contains("wa.me/") || target.Contains("api.whatsapp.com"))
                    {
                        try
                        {
                            string phonePart = "";
                            string textPart = "";

                            var qIdx = target.IndexOf('?');
                            var basePart = qIdx != -1 ? target.Substring(0, qIdx) : target;
                            var queryPart = qIdx != -1 ? target.Substring(qIdx + 1) : "";

                            if (basePart.Contains("wa.me/"))
                            {
                                phonePart = basePart.Substring(basePart.IndexOf("wa.me/") + 6).Trim('/');
                            }
                            else if (queryPart.Contains("phone="))
                            {
                                var pMatch = System.Text.RegularExpressions.Regex.Match(queryPart, @"(?:^|&)phone=([^&]+)");
                                if (pMatch.Success) phonePart = Uri.UnescapeDataString(pMatch.Groups[1].Value);
                            }

                            var tMatch = System.Text.RegularExpressions.Regex.Match(queryPart, @"(?:^|&)text=([^&]+)");
                            if (tMatch.Success) textPart = Uri.UnescapeDataString(tMatch.Groups[1].Value);

                            phonePart = PhoneNumberHelper.NormalizeForWhatsApp(phonePart);

                            string waScheme = $"whatsapp://send?phone={phonePart}";
                            if (!string.IsNullOrEmpty(textPart))
                            {
                                waScheme += $"&text={Uri.EscapeDataString(textPart)}";
                            }

                            var waUri = new Uri(waScheme);
                            if (await Microsoft.Maui.ApplicationModel.Launcher.Default.CanOpenAsync(waUri))
                            {
                                await Microsoft.Maui.ApplicationModel.Launcher.Default.OpenAsync(waUri);
                                return;
                            }

                            if (await Microsoft.Maui.ApplicationModel.Launcher.Default.CanOpenAsync(new Uri(target)))
                            {
                                await Microsoft.Maui.ApplicationModel.Launcher.Default.OpenAsync(new Uri(target));
                                return;
                            }
                        }
                        catch (Exception waEx)
                        {
                            Console.WriteLine($"ANTIGRAVITY_LOG: Direct WhatsApp launch error: {waEx.Message}");
                        }
                    }
                    else if (target.Contains("t.me/share/url?"))
                    {
                        target = "tg://msg_url?" + target.Substring(target.IndexOf("t.me/share/url?") + 14);
                    }

                    await Microsoft.Maui.ApplicationModel.Launcher.Default.OpenAsync(new Uri(target));
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"ANTIGRAVITY_LOG: External link open error: {ex.Message}");
                    try
                    {
                        await Microsoft.Maui.ApplicationModel.Browser.Default.OpenAsync(
                            new Uri(url),
                            Microsoft.Maui.ApplicationModel.BrowserLaunchMode.SystemPreferred);
                    }
                    catch { }
                }
            });
            return;
        }

        // Add parameter mobileapp=1 automatically contextually if not present?
        // Navigation within the same domain
        LoadingOverlay.IsVisible = true;
    }

    private async void MainWebView_Navigated(object sender, WebNavigatedEventArgs e)
    {
        LoadingOverlay.IsVisible = false;

        if (e.Result != WebNavigationResult.Success)
        {
            Console.WriteLine($"ANTIGRAVITY_LOG: WebView Navigation Failed. Result: {e.Result}, Url: {e.Url}");
            ShowOfflineState(true);
            return;
        }

        // Update current URL for refresh functionality
        _currentUrl = e.Url;

        // Execute any deferred deep link / notification navigation that was waiting for WebView to load
        if (!string.IsNullOrEmpty(Khadamat.MobileApp.Services.DeepLinkBridge.PendingRoute))
        {
            var pendingTarget = Khadamat.MobileApp.Services.DeepLinkBridge.PendingRoute;
            Khadamat.MobileApp.Services.DeepLinkBridge.PendingRoute = null;
            if (pendingTarget != "/" && pendingTarget != "//")
            {
                _ = Task.Run(async () =>
                {
                    await Task.Delay(500);
                    await MainThread.InvokeOnMainThreadAsync(async () =>
                    {
                        await NavigateToInternalRoute(pendingTarget);
                    });
                });
            }
        }

        // Inject JS to persist nativeapp=1 across session and sync routing
        try
        {
            await MainWebView.EvaluateJavaScriptAsync(@"
                (function() {
                    // Save nativeapp flag in sessionStorage so Blazor can read it
                    sessionStorage.setItem('nativeapp', '1');
                    sessionStorage.setItem('nativeSupportsContactPicker', '1');
                    window.isKhadamawyMobileApp = true;
                    window.nativeSupportsContactPicker = true;
                    
                    if (window.__khadamat_nav_sync) return;
                    window.__khadamat_nav_sync = true;
                    window.__khadamat_history_depth = 0;

                    function notifyMaui(url) {
                        try {
                            let iframe = document.getElementById('__khadamat_nav_frame');
                            if (!iframe) {
                                iframe = document.createElement('iframe');
                                iframe.id = '__khadamat_nav_frame';
                                iframe.style.display = 'none';
                                document.body.appendChild(iframe);
                            }
                            if (iframe.contentWindow) {
                                iframe.contentWindow.location.replace('khadamat://routechange?path=' + encodeURIComponent(url));
                            } else {
                                iframe.src = 'khadamat://routechange?path=' + encodeURIComponent(url);
                            }
                        } catch(e) {}
                    }

                    const originalPush = history.pushState;
                    history.pushState = function() {
                        window.__khadamat_history_depth = (window.__khadamat_history_depth || 0) + 1;
                        originalPush.apply(this, arguments);
                        notifyMaui(arguments[2] || location.pathname);
                    };

                    const originalReplace = history.replaceState;
                    history.replaceState = function() {
                        originalReplace.apply(this, arguments);
                        notifyMaui(arguments[2] || location.pathname);
                    };

                    window.addEventListener('popstate', () => {
                        if (window.__khadamat_history_depth && window.__khadamat_history_depth > 0) {
                            window.__khadamat_history_depth--;
                        }
                        notifyMaui(location.pathname + location.search);
                    });

                    // Send initial route configuration
                    notifyMaui(location.pathname + location.search);
                })();
            ");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"ANTIGRAVITY_LOG: JS injection error: {ex.Message}");
        }
    }

    private async Task RunWebViewDiagnosticsAsync(string webUrl, string apiUrl)
    {
        var report = new System.Text.StringBuilder();
        report.AppendLine("=== تقرير تشخيص الـ WebView ===");
        report.AppendLine($"وقت الاختبار: {DateTime.Now}");
        report.AppendLine($"نوع الشبكة: {Connectivity.Current.NetworkAccess}");
        
        // Test 1: Web URL
        report.AppendLine("\n1. اختبار رابط موقع الويب:");
        report.AppendLine($"الرابط: {webUrl}");
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
            var response = await client.GetAsync(webUrl);
            report.AppendLine($"حالة الرد: {response.StatusCode} ({(int)response.StatusCode})");
            report.AppendLine($"النجاح: {response.IsSuccessStatusCode}");
        }
        catch (Exception ex)
        {
            report.AppendLine($"[خطأ]: {ex.Message}");
            if (ex.InnerException != null)
                report.AppendLine($"[التفاصيل]: {ex.InnerException.Message}");
        }

        // Test 2: API URL
        report.AppendLine("\n2. اختبار رابط الـ API:");
        report.AppendLine($"الرابط: {apiUrl}");
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
            var response = await client.GetAsync($"{apiUrl.TrimEnd('/')}/v1/settings");
            report.AppendLine($"حالة الرد: {response.StatusCode} ({(int)response.StatusCode})");
            report.AppendLine($"النجاح: {response.IsSuccessStatusCode}");
        }
        catch (Exception ex)
        {
            report.AppendLine($"[خطأ]: {ex.Message}");
            if (ex.InnerException != null)
                report.AppendLine($"[التفاصيل]: {ex.InnerException.Message}");
        }

        await KhadamatDialogHelper.ShowAlertAsync("تقرير التشخيص", report.ToString(), "موافق", MobileDialogType.Info, this);
    }

    private static DateTime _lastBackPressTime = DateTime.MinValue;

    public bool HandleBackButtonInternal()
    {
        // 0. If Flyout (side menu) is open, close it first
        if (Shell.Current != null && Shell.Current.FlyoutIsPresented)
        {
            Console.WriteLine("ANTIGRAVITY_LOG: Back button pressed — closing open flyout/sidebar.");
            Shell.Current.FlyoutIsPresented = false;
            return true; // Consumed
        }

        // 1. Try to go back in the WebView (Blazor SPA internal history or modal dismissal)
        if (MainWebView != null)
        {
            try
            {
                MainThread.BeginInvokeOnMainThread(async () =>
                {
                    try
                    {
                        string safeBaseRoute = (_route ?? "").Trim('/').ToLower();

                        // Evaluate JS:
                        // A) If a modal/dialog/backdrop is open, dismiss it.
                        // B) If on nomination screen or any nominate subroute, go back to Home directly.
                        // C) If we navigated deeper inside this tab (or path != base route), go back in history.
                        // D) If at the root of this tab, report 'at_root'.
                        var jsScript = $@"(function() {{
                            try {{
                                // A. Dismiss open modal if present
                                var openModal = document.querySelector('.modal.show, .swal2-container, #nominateProviderModal');
                                if (openModal) {{
                                    var closeBtn = openModal.querySelector('.btn-close, [data-bs-dismiss=""modal""], .swal2-close, .swal2-confirm, .swal2-cancel');
                                    if (closeBtn) {{
                                        closeBtn.click();
                                    }} else {{
                                        openModal.click();
                                    }}
                                    return 'modal_closed';
                                }}

                                var path = (window.location.pathname || '').replace(/^\/+|\/+$/g, '').toLowerCase();
                                var base = '{safeBaseRoute}';
                                var depth = window.__khadamat_history_depth || 0;

                                // B. If on nomination screen or any nominate subroute, go back to Home directly
                                if (path === 'nominate' || path.indexOf('nominate') !== -1) {{
                                    if (window.Blazor) {{
                                        history.pushState(null, '', '/');
                                        window.dispatchEvent(new Event('popstate'));
                                    }} else {{
                                        window.location.href = '/';
                                    }}
                                    return 'went_back';
                                }}

                                var isTabRoot = (path === base) || 
                                                (base === '' && (path === '' || path === 'index.html' || path === 'client_home' || path === 'guest_home'));

                                // C. If not at tab root or we have pushed internal history, navigate back
                                if (!isTabRoot || depth > 0) {{
                                    if (window.history.length > 1) {{
                                        window.history.back();
                                    }} else {{
                                        var targetRoot = base ? ('/' + base) : '/';
                                        if (window.Blazor) {{
                                            history.pushState(null, '', targetRoot);
                                            window.dispatchEvent(new Event('popstate'));
                                        }} else {{
                                            window.location.href = targetRoot;
                                        }}
                                    }}
                                    return 'went_back';
                                }}
                            }} catch(e) {{}}
                            return 'at_root';
                        }})()";

                        var jsResult = await MainWebView.EvaluateJavaScriptAsync(jsScript);
                        string res = (jsResult ?? "").Trim('\"', ' ');

                        if (res == "modal_closed" || res == "went_back")
                        {
                            Console.WriteLine($"ANTIGRAVITY_LOG: Back navigation handled in WebView: {res}");
                            return;
                        }

                        // If at root of this tab's WebView:
                        if (res == "at_root" || string.IsNullOrEmpty(res))
                        {
                            // A) If native MAUI Shell navigation stack has pages, pop
                            if (Shell.Current != null && Shell.Current.Navigation.NavigationStack.Count > 1)
                            {
                                await Shell.Current.Navigation.PopAsync();
                                return;
                            }

                            // B) If on another tab than Home, return to Home Tab
                            var currentState = Shell.Current?.CurrentState;
                            var currentRoute = currentState != null ? currentState.Location.ToString() : "";
                            bool isHomeTab = currentRoute.Contains("Home") || currentRoute.Contains("Dashboard") || currentRoute == "//";

                            if (!isHomeTab)
                            {
                                Console.WriteLine($"ANTIGRAVITY_LOG: At root of sub-tab ('{currentRoute}'), returning to Home Tab.");
                                string targetHome = (Shell.Current?.BindingContext is ViewModels.ShellViewModel vm && vm.IsProviderActive) 
                                    ? "//Provider_Dashboard" 
                                    : (Shell.Current?.BindingContext is ViewModels.ShellViewModel vm2 && vm2.IsAuthenticated ? "//Client_Home" : "//Guest_Home");
                                
                                try 
                                { 
                                    if (Shell.Current != null)
                                        await Shell.Current.GoToAsync(targetHome); 
                                } 
                                catch { }
                                return;
                            }

                            // C) User is on the Home page tab at the root: require double-tap to minimize
                            var now = DateTime.Now;
                            if ((now - _lastBackPressTime).TotalSeconds < 2.5)
                            {
                                Console.WriteLine("ANTIGRAVITY_LOG: Double back pressed on Home — minimizing app.");
#if ANDROID
                                var activity = Microsoft.Maui.ApplicationModel.Platform.CurrentActivity;
                                if (activity != null)
                                {
                                    activity.MoveTaskToBack(true);
                                }
                                else
                                {
                                    Android.OS.Process.KillProcess(Android.OS.Process.MyPid());
                                }
#else
                                Microsoft.Maui.Controls.Application.Current?.Quit();
#endif
                            }
                            else
                            {
                                _lastBackPressTime = now;
#if ANDROID
                                Android.Widget.Toast.MakeText(Android.App.Application.Context, "اضغط مرة أخرى للخروج من التطبيق", Android.Widget.ToastLength.Short)?.Show();
#endif
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"ANTIGRAVITY_LOG: Back button JS error: {ex.Message}");
                        if (MainWebView.CanGoBack) MainWebView.GoBack();
                    }
                });

                return true; // Consumed — prevents immediate unhandled minimization
            }
            catch (Exception ex)
            {
                Console.WriteLine($"ANTIGRAVITY_LOG: Back button exception: {ex.Message}");
            }
        }

        // 2. Try to go back in the Shell navigation stack (if we pushed any pages)
        if (Shell.Current != null && Shell.Current.Navigation.NavigationStack.Count > 1)
        {
            Console.WriteLine("ANTIGRAVITY_LOG: Shell stack has items, popping page.");
            Shell.Current.Navigation.PopAsync();
            return true;
        }

        return false;
    }

    protected override bool OnBackButtonPressed()
    {
        return HandleBackButtonInternal();
    }

    private async Task HandleNativeExternalLogin(string provider, string fallbackBaseUrl = "")
    {
        try
        {
            string defaultBase = !string.IsNullOrEmpty(fallbackBaseUrl) ? fallbackBaseUrl : Microsoft.Maui.Storage.Preferences.Default.Get("WebAppBaseUrl", "");
            string apiBaseUrl = Microsoft.Maui.Storage.Preferences.Default.Get("ApiBaseUrl", defaultBase);
            string webAppBaseUrl = Microsoft.Maui.Storage.Preferences.Default.Get("WebAppBaseUrl", defaultBase);
            
            var callbackUrl = "khadamat://callback";
            var authUrl = $"{apiBaseUrl.TrimEnd('/')}/v1/auth/external-login?provider={provider}&redirectUrl={Uri.EscapeDataString(callbackUrl)}";
            
            Console.WriteLine($"ANTIGRAVITY_LOG: Starting native external login for {provider} using URL: {authUrl}");
            
            var authenticator = new MauiExternalAuthService();
            var authResult = await authenticator.AuthenticateAsync(provider, authUrl, "khadamat");
            
            if (authResult != null && !string.IsNullOrEmpty(authResult.Token))
            {
                Console.WriteLine($"ANTIGRAVITY_LOG: Native auth succeeded. Token received.");
                
                // Redirect the WebView to the login-callback page with the tokens
                var targetUrl = $"{webAppBaseUrl.TrimEnd('/')}/login-callback?token={Uri.EscapeDataString(authResult.Token)}&refreshToken={Uri.EscapeDataString(authResult.RefreshToken ?? "")}&nativeapp=1";
                
                LoadUrl(targetUrl, true);
            }
            else if (authResult != null && !string.IsNullOrEmpty(authResult.Error))
            {
                Console.WriteLine($"ANTIGRAVITY_LOG: Native auth failed. Error: {authResult.Error}");
                
                // Redirect back to login page with error
                var targetUrl = $"{webAppBaseUrl.TrimEnd('/')}/login?error={Uri.EscapeDataString(authResult.Error)}&nativeapp=1";
                LoadUrl(targetUrl, true);
            }
            else
            {
                Console.WriteLine($"ANTIGRAVITY_LOG: Native auth was cancelled by the user.");
                // User cancelled, redirect back to login page with a cancelled error
                var targetUrl = $"{webAppBaseUrl.TrimEnd('/')}/login?error={Uri.EscapeDataString("user_cancelled")}&nativeapp=1";
                LoadUrl(targetUrl, true);
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"ANTIGRAVITY_LOG: Exception in HandleNativeExternalLogin: {ex.Message}");
            
            string defaultBase = !string.IsNullOrEmpty(fallbackBaseUrl) ? fallbackBaseUrl : Microsoft.Maui.Storage.Preferences.Default.Get("WebAppBaseUrl", "");
            string webAppBaseUrl = Microsoft.Maui.Storage.Preferences.Default.Get("WebAppBaseUrl", defaultBase);
            var targetUrl = $"{webAppBaseUrl.TrimEnd('/')}/login?error={Uri.EscapeDataString(ex.Message)}&nativeapp=1";
            LoadUrl(targetUrl, true);
        }
    }
}

