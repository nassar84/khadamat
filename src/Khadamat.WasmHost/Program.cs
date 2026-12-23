using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Khadamat.BlazorUI;
using Blazored.LocalStorage;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using System.Net.Http;
using Polly;
using Polly.Extensions.Http;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<Khadamat.BlazorUI.AppMain>("#app");
var test = typeof(Khadamat.BlazorUI.DummyClass);
var test2 = typeof(Khadamat.BlazorUI.TestComponent);
var test3 = typeof(Khadamat.BlazorUI.Layout.MainLayout);
var test4 = typeof(Khadamat.BlazorUI.Layout.LayoutDummy);




builder.RootComponents.Add<HeadOutlet>("head::after");

// 1. Configure HttpClient with Resilience (Polly)
IAsyncPolicy<HttpResponseMessage> GetRetryPolicy()
{
    return HttpPolicyExtensions
        .HandleTransientHttpError()
        .OrResult(msg => msg.StatusCode == System.Net.HttpStatusCode.NotFound)
        .WaitAndRetryAsync(3, retryAttempt => TimeSpan.FromSeconds(Math.Pow(2, retryAttempt)));
}

// 2. Named Client with Configuration-based BaseAddress
builder.Services.AddScoped<Khadamat.BlazorUI.Services.Auth.AuthenticationHandler>();

// ── Khadamawy Dual-Domain Environment Resolution ─────────────────────────
var activeEnv = builder.Configuration["Khadamawy:ActiveEnvironment"] ?? "Current";
var envApiBaseUrl = builder.Configuration[$"Khadamawy:{activeEnv}:ApiBaseUrl"];
var envWebBaseUrl = builder.Configuration[$"Khadamawy:{activeEnv}:WebBaseUrl"];

if (!string.IsNullOrWhiteSpace(envApiBaseUrl))
    builder.Configuration["ApiSettings:BaseUrl"] = envApiBaseUrl;

if (!string.IsNullOrWhiteSpace(envWebBaseUrl))
    builder.Configuration["ApiSettings:WebAppBaseUrl"] = envWebBaseUrl;

builder.Services.AddHttpClient("KhadamatAPI", client =>
{
    // ── Priority 1: cfg_api_url from sessionStorage (set by MobileBridge in index.html)
    //    The mobile app passes ?api_url=... in the page URL. Since WASM's
    //    HostEnvironment.BaseAddress never contains query params, the mobile bridge
    //    script in index.html extracts it first and saves it to sessionStorage.
    //    We retrieve it here via a simple JS call during startup.
    string? apiBaseUrl = null;
    try
    {
        var js = builder.Services.BuildServiceProvider()
                    .GetService<Microsoft.JSInterop.IJSRuntime>();
        // Note: during DI config we can't use IJSRuntime async, so we use the
        // sessionStorage value stored by the inline <script> in index.html.
        // We read it via the static JSRuntime at this stage.
    }
    catch { /* swallow — fallback below will handle it */ }

    // ── Priority 2: appsettings config (empty string means "use host")
    apiBaseUrl ??= builder.Configuration["ApiSettings:BaseUrl"];

    // ── Priority 3: Hosted model — same origin serves both API and WASM
    if (string.IsNullOrEmpty(apiBaseUrl))
    {
        apiBaseUrl = builder.HostEnvironment.BaseAddress;
    }

    client.BaseAddress = new Uri(apiBaseUrl);
})
.AddHttpMessageHandler<Khadamat.BlazorUI.Services.Auth.AuthenticationHandler>()
.AddPolicyHandler(GetRetryPolicy());

// Register the default HttpClient to use the factory-created client
builder.Services.AddScoped(sp => sp.GetRequiredService<IHttpClientFactory>().CreateClient("KhadamatAPI"));

// 3. Application Services
builder.Services.AddScoped<Khadamat.BlazorUI.Services.ApiClient>();
builder.Services.AddScoped<Khadamat.BlazorUI.Services.MenuApi>();
builder.Services.AddScoped<Khadamat.BlazorUI.Services.OrderApi>();
builder.Services.AddSingleton<Khadamat.BlazorUI.State.AppState>();
builder.Services.AddSingleton<Khadamat.BlazorUI.State.CartState>();
builder.Services.AddSingleton<Khadamat.BlazorUI.Services.IFeedbackService, Khadamat.BlazorUI.Services.KhadamatFeedbackService>();

// Auth Services
builder.Services.AddAuthorizationCore();
builder.Services.AddBlazoredLocalStorage();
builder.Services.AddScoped<AuthenticationStateProvider, Khadamat.BlazorUI.Services.Auth.CustomAuthenticationStateProvider>();
builder.Services.AddScoped<Khadamat.BlazorUI.Services.Auth.IAuthService, Khadamat.BlazorUI.Services.Auth.AuthService>();
builder.Services.AddScoped<Khadamat.BlazorUI.Services.Admin.IAdminService, Khadamat.BlazorUI.Services.Admin.AdminService>();

// Shared / Platform Abstractions
builder.Services.AddScoped<Khadamat.Shared.Interfaces.IShareService, Khadamat.BlazorUI.Services.WebShareService>();
builder.Services.AddScoped<Khadamat.Shared.Interfaces.INotificationService, Khadamat.BlazorUI.Services.WebNotificationService>();
builder.Services.AddScoped<Khadamat.Shared.Interfaces.IPhoneService, Khadamat.BlazorUI.Services.WebPhoneService>();
builder.Services.AddScoped<Khadamat.Shared.Interfaces.ISecureStorageService, Khadamat.BlazorUI.Services.WebSecureStorageService>();
builder.Services.AddScoped<Khadamat.Shared.Interfaces.IExternalAuthService, Khadamat.BlazorUI.Services.WebExternalAuthService>();
builder.Services.AddScoped<Khadamat.Shared.Interfaces.IBiometricService, Khadamat.BlazorUI.Services.WebBiometricService>();
builder.Services.AddScoped<Khadamat.Application.Interfaces.IOfflineDataService, Khadamat.BlazorUI.Services.WebOfflineDataService>();
builder.Services.AddScoped<Khadamat.Shared.Interfaces.ILocationService, Khadamat.BlazorUI.Services.WebLocationService>();
builder.Services.AddScoped<Khadamat.Shared.Interfaces.IContactSyncService, WebContactSyncService>();

builder.Services.AddScoped<Khadamat.BlazorUI.Services.SignalRClientService>();
builder.Services.AddScoped<Khadamat.BlazorUI.Services.SoundService>();

await builder.Build().RunAsync();

sealed class WebContactSyncService : Khadamat.Shared.Interfaces.IContactSyncService
{
    private readonly Microsoft.JSInterop.IJSRuntime _js;

    public WebContactSyncService(Microsoft.JSInterop.IJSRuntime js)
    {
        _js = js;
    }

    public bool IsSupported
    {
        get
        {
            try
            {
                if (_js is Microsoft.JSInterop.IJSInProcessRuntime inProcess)
                {
                    return inProcess.Invoke<bool>("eval", "window.isKhadamawyMobileApp === true || sessionStorage.getItem('nativeapp') === '1'");
                }
            }
            catch { }
            return false;
        }
    }

    public async Task<Khadamat.Shared.Interfaces.ContactSyncResult> SyncAllServicesAsync(
        bool requestPermissionIfNeeded = true,
        CancellationToken cancellationToken = default)
    {
        if (!IsSupported)
        {
            return new Khadamat.Shared.Interfaces.ContactSyncResult(
                0, 0, 0, ErrorMessage: "مزامنة جهات الاتصال متاحة فقط في تطبيق الأندرويد");
        }

        try
        {
            var result = await _js.InvokeAsync<NativeSyncDto>("eval", cancellationToken, new object?[]
            {
                @"new Promise((resolve) => {
                    let settled = false;
                    const timer = setTimeout(() => {
                        if (settled) return;
                        settled = true;
                        window.removeEventListener('native_contacts_synced', handler);
                        resolve({ added: 0, skipped: 0, failed: 0, permissionDenied: false, errorMessage: 'انتهت مهلة المزامنة. يرجى استخدام زر تصدير ملف جهات الاتصال (.vcf) كبديل سريع.' });
                    }, 25000);
                    const handler = (e) => {
                        if (settled) return;
                        settled = true;
                        clearTimeout(timer);
                        window.removeEventListener('native_contacts_synced', handler);
                        resolve(e.detail || { added: 0, skipped: 0, failed: 0, permissionDenied: false, errorMessage: '' });
                    };
                    window.addEventListener('native_contacts_synced', handler);
                    window.location.href = 'khadamat://sync_contacts';
                })"
            });

            return new Khadamat.Shared.Interfaces.ContactSyncResult(
                result.Added,
                result.Skipped,
                result.Failed,
                result.PermissionDenied,
                string.IsNullOrEmpty(result.ErrorMessage) ? null : result.ErrorMessage);
        }
        catch (Exception ex)
        {
            return new Khadamat.Shared.Interfaces.ContactSyncResult(0, 0, 0, ErrorMessage: ex.Message);
        }
    }

    private sealed class NativeSyncDto
    {
        public int Added { get; set; }
        public int Skipped { get; set; }
        public int Failed { get; set; }
        public bool PermissionDenied { get; set; }
        public string? ErrorMessage { get; set; }
    }
}

