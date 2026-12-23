using Khadamat.MobileApp.Services;
using MauiApp = Microsoft.Maui.Controls.Application;

namespace Khadamat.MobileApp;

public partial class App : MauiApp
{
    private readonly Views.WelcomePage _welcomePage;

    public App(
        Views.WelcomePage welcomePage,
        ILocalReminderScheduler reminderScheduler,
        Khadamat.Shared.Interfaces.IContactSyncService contactSyncService)
    {
        try 
        {
            InitializeComponent();
            _welcomePage = welcomePage;

            // Simple safe theme initialization
            string savedTheme = Microsoft.Maui.Storage.Preferences.Default.Get("AppTheme", "default");
            ApplyInitialTheme(savedTheme);

            // Handle DeepLink safely
            DeepLinkBridge.OnDeepLinkReceived += async (url) => 
            {
                await NavigateDeepLinkSafelyAsync(url);
            };

            // Handle Notification Tap safely (Push & Scheduled Reminders)
            DeepLinkBridge.OnNotificationTapped += async (tapData) =>
            {
                await HandleNotificationTapSafelyAsync(tapData);
            };

            // In-app reminder dialog handler
            reminderScheduler.OnInAppReminderDue += (reminder) =>
            {
                MainThread.BeginInvokeOnMainThread(async () =>
                {
                    try
                    {
                        if (Current?.MainPage != null)
                        {
                            bool open = await Khadamat.MobileApp.Helpers.KhadamatDialogHelper.ShowConfirmAsync(
                                reminder.Title,
                                reminder.Message,
                                "انتقال الآن",
                                "لاحقاً",
                                Khadamat.MobileApp.Views.Popups.MobileDialogType.Info,
                                Current.MainPage
                            );
                            reminderScheduler.MarkInAppReminderSeen(reminder.Id);
                            if (open && !string.IsNullOrEmpty(reminder.ActionRoute))
                            {
                                await NavigateDeepLinkSafelyAsync(reminder.ActionRoute);
                            }
                        }
                    }
                    catch { }
                });
            };

            // Initialize local reminders and sync schedule in background
            _ = Task.Run(async () =>
            {
                await Task.Delay(1000); // Allow app bootstrap to complete first
                await reminderScheduler.InitializeAsync();
            });

            // Register FCM device token with backend API in background with retry
            _ = Task.Run(async () =>
            {
                await Task.Delay(2000);
                for (int attempt = 1; attempt <= 2; attempt++)
                {
                    try
                    {
                        using var scope = IPlatformApplication.Current?.Services?.CreateScope();
                        var fcmService = scope?.ServiceProvider.GetService<FcmTokenRegistrationService>();
                        if (fcmService != null)
                        {
                            await fcmService.RegisterTokenAsync();
                            break;
                        }
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[FCM Boot] Attempt {attempt} error: {ex.Message}");
                    }
                    await Task.Delay(7000);
                }
            });
            // Check for app updates from backend (Google Play / APK)
            _ = Task.Run(async () =>
            {
                await Task.Delay(3000);
                await CheckForAppUpdateAsync();
            });
        }
        catch (Exception ex)
        {
            Console.WriteLine($"ANTIGRAVITY_LOG: [CRITICAL APP INIT ERROR] {ex.Message}");
        }
    }

    private async Task CheckForAppUpdateAsync()
    {
        try
        {
            using var scope = IPlatformApplication.Current?.Services?.CreateScope();
            var http = scope?.ServiceProvider.GetService<HttpClient>();
            if (http == null) return;

            var apiBase = Microsoft.Maui.Storage.Preferences.Default.Get("ApiBaseUrl", "https://khadamawy.eis-dev.com/").TrimEnd('/') + "/";
            var currentVer = AppInfo.Current.VersionString;
            int.TryParse(AppInfo.Current.BuildString, out var currentBuild);

            var url = $"{apiBase}v1/settings/version-check?version={Uri.EscapeDataString(currentVer)}&build={currentBuild}";
            var json = await http.GetStringAsync(url);
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            var root = doc.RootElement;

            bool hasUpdate = root.TryGetProperty("hasUpdate", out var hu) && hu.GetBoolean();
            bool isForce = root.TryGetProperty("isForceUpdate", out var fu) && fu.GetBoolean();
            if (!hasUpdate && !isForce) return;

            int latestBuild = root.TryGetProperty("latestBuild", out var lb) ? lb.GetInt32() : 0;
            string latestVersion = root.TryGetProperty("latestVersion", out var lv) ? (lv.GetString() ?? "") : "";
            string message = root.TryGetProperty("message", out var msg) ? (msg.GetString() ?? "يتوفر إصدار جديد من تطبيق خدماوي.") : "يتوفر إصدار جديد من تطبيق خدماوي.";
            string playUrl = root.TryGetProperty("googlePlayUrl", out var gp) && !string.IsNullOrWhiteSpace(gp.GetString())
                ? gp.GetString()!
                : "https://play.google.com/store/apps/details?id=com.nassar84.khadamawy";

            if (!isForce && latestBuild > 0)
            {
                int dismissedBuild = Microsoft.Maui.Storage.Preferences.Default.Get("DismissedUpdateBuild", 0);
                if (dismissedBuild >= latestBuild) return;
            }

            MainThread.BeginInvokeOnMainThread(async () =>
            {
                try
                {
                    if (Current?.MainPage == null) return;

                    var fullMsg = $"{message}\n\nالإصدار الحالي: {currentVer}\nالإصدار الجديد: {latestVersion}";
                    bool updateNow = await Khadamat.MobileApp.Helpers.KhadamatDialogHelper.ShowConfirmAsync(
                        "تحديث جديد متاح 🚀",
                        fullMsg,
                        "تحديث الآن",
                        isForce ? "تحديث الآن" : "لاحقاً",
                        Khadamat.MobileApp.Views.Popups.MobileDialogType.Info,
                        Current.MainPage
                    );

                    if (updateNow || isForce)
                    {
                        await Launcher.Default.OpenAsync(new Uri(playUrl));
                    }
                    else if (latestBuild > 0)
                    {
                        Microsoft.Maui.Storage.Preferences.Default.Set("DismissedUpdateBuild", latestBuild);
                    }
                }
                catch { }
            });
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[UpdateCheck] Error: {ex.Message}");
        }
    }

    private void ApplyInitialTheme(string theme)
    {
        try 
        {
            string primaryHex = theme switch
            {
                "sunset" => "#ea580c",
                "ocean" => "#0284c7",
                "forest" => "#16a34a",
                "lavender" => "#9333ea",
                "royal" => "#1e40af",
                _ => "#1e40af"
            };
            Resources["Primary"] = Color.FromArgb(primaryHex);
        }
        catch { }
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        Page initialPage;
        bool hasCompleted = Microsoft.Maui.Storage.Preferences.Default.Get("HasCompletedOnboarding", false);
        
        if (hasCompleted)
        {
            // By-pass the Welcome page if they have already opened the app before
            initialPage = _welcomePage.AppShellInstance;
        }
        else
        {
            initialPage = _welcomePage;
        }

        var window = new Window(initialPage) { Title = "Khadamat" };
        window.FlowDirection = FlowDirection.RightToLeft;
        return window;
    }

    public static async Task HandleNotificationTapSafelyAsync(NotificationTapData tapData)
    {
        if (tapData == null) return;

        string targetRoute = !string.IsNullOrWhiteSpace(tapData.Route) && tapData.Route != "/" && tapData.Route != "//"
            ? tapData.Route
            : "notifications";

        // 1. Navigate to specific route if available; otherwise go to notifications list
        await NavigateDeepLinkSafelyAsync(targetRoute);

        // 2. Display the notification text in an in-app dialog so the user can easily read it
        if (!string.IsNullOrWhiteSpace(tapData.Message) && !string.IsNullOrWhiteSpace(tapData.Title))
        {
            MainThread.BeginInvokeOnMainThread(async () =>
            {
                try
                {
                    // Delay slightly to give page time to mount
                    await Task.Delay(800);
                    if (Current?.MainPage != null)
                    {
                        await Khadamat.MobileApp.Helpers.KhadamatDialogHelper.ShowAlertAsync(
                            tapData.Title,
                            tapData.Message,
                            "حسناً",
                            Khadamat.MobileApp.Views.Popups.MobileDialogType.Info,
                            Current.MainPage
                        );
                    }
                }
                catch { }
            });
        }
    }

    public static async Task NavigateDeepLinkSafelyAsync(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) 
        {
            url = "notifications";
        }

        var clean = url.Trim();
        if (clean == "/" || clean == "//")
        {
            clean = "notifications";
        }

        // Strip scheme / host if full URI
        clean = clean.Replace("khadamat://", "").Replace("https://khadamat.com/", "").TrimStart('/');
        if (string.IsNullOrWhiteSpace(clean))
        {
            clean = "notifications";
        }

        // If Shell is not ready yet (e.g. cold start), retry up to 20 times (10 seconds total)
        for (int i = 0; i < 20; i++)
        {
            if (Shell.Current is AppShell appShell)
            {
                await appShell.HandleDeepLink(clean);
                return;
            }
            else if (Shell.Current?.BindingContext is ViewModels.ShellViewModel vm)
            {
                int wait = 0;
                while (vm.IsBusy && wait < 20)
                {
                    await Task.Delay(250);
                    wait++;
                }
                await vm.NavigateCommand.ExecuteAsync(clean);
                return;
            }
            await Task.Delay(500);
        }

        try
        {
            if (Shell.Current != null)
            {
                await Shell.Current.GoToAsync($"//HomePage?route={Uri.EscapeDataString(clean)}");
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[App] Deep link navigation failed: {ex.Message}");
        }
    }
}
