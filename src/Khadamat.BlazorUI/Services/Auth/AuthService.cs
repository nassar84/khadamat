using System.Net.Http.Json;
using Blazored.LocalStorage;
using Khadamat.Application.DTOs;
using Khadamat.Application.Common.Models;
using Microsoft.AspNetCore.Components.Authorization;
using Khadamat.BlazorUI.State;
using Khadamat.BlazorUI.Helpers;
using Microsoft.JSInterop;

namespace Khadamat.BlazorUI.Services.Auth;

public class AuthService : IAuthService
{
    private readonly HttpClient _httpClient;
    private readonly AuthenticationStateProvider _authenticationStateProvider;
    private readonly ILocalStorageService _localStorage;
    private readonly Khadamat.Shared.Interfaces.ISecureStorageService _secureStorage;
    private readonly AppState _appState;
    private readonly IJSRuntime _js;

    public AuthService(HttpClient httpClient,
                       AuthenticationStateProvider authenticationStateProvider,
                       ILocalStorageService localStorage,
                       Khadamat.Shared.Interfaces.ISecureStorageService secureStorage,
                       AppState appState,
                       IJSRuntime js)
    {
        _httpClient = httpClient;
        _authenticationStateProvider = authenticationStateProvider;
        _localStorage = localStorage;
        _secureStorage = secureStorage;
        _appState = appState;
        _js = js;
    }

    private async Task NotifyNativeApp(string message, string? data = null)
    {
        if (!_appState.IsNativeApp) return;

        try
        {
            var url = $"khadamat://auth/{message}";
            if (!string.IsNullOrEmpty(data))
            {
                url += $"?data={Uri.EscapeDataString(data)}";
            }
            var jsCode = $@"
                (function() {{
                    try {{
                        const iframe = document.createElement('iframe');
                        iframe.style.display = 'none';
                        iframe.src = '{url}';
                        document.body.appendChild(iframe);
                        setTimeout(() => {{ try {{ iframe.remove(); }} catch(e){{}} }}, 600);
                    }} catch(e) {{
                        console.error('NotifyNativeApp error:', e);
                    }}
                }})();";
            await _js.InvokeVoidAsync("eval", jsCode);
        }
        catch { /* Fallback or ignore if not in native webview */ }
    }

    public async Task<AuthResponse?> Login(LoginRequest loginRequest)
    {
        var response = await _httpClient.PostAsJsonAsync("v1/auth/login", loginRequest);

        if (response.IsSuccessStatusCode)
        {
            var result = await response.Content.ReadFromJsonAsync<ApiResponse<AuthResponse>>();
            if (result?.Success == true && result.Data != null)
            {
                await _secureStorage.SaveAsync("authToken", result.Data.Token);
                await _secureStorage.SaveAsync("refreshToken", result.Data.RefreshToken);

                _appState.UserToken = result.Data.Token;
                ((CustomAuthenticationStateProvider)_authenticationStateProvider).MarkUserAsAuthenticated(result.Data.Token);
                
                // Fetch full profile immediately
                var profile = await GetProfileAsync(); 
                
                // Notify native app with full profile data
                if (profile?.Success == true && profile.Data != null)
                {
                    var p = profile.Data;
                    if (p.Roles != null && p.Roles.Any())
                    {
                        var role = p.Roles.FirstOrDefault();
                        _appState.UserRole = role switch
                        {
                            "SuperAdmin" => "مدير خارق",
                            "SystemAdmin" => "مدير نظام",
                            _ => p.IsProvider ? "مقدم خدمة" : "عميل"
                        };
                    }
                    if (_appState.IsAdmin)
                    {
                        _appState.SwitchMode(AppState.UserAppMode.Admin);
                    }
                    else if ((result.Data.IsProvider || p.IsProvider) && !_appState.IsAdmin)
                    {
                        _appState.IsProviderMode = true;
                    } 
                    var is_admin = p.Roles.Any(r => r == "SystemAdmin" || r == "SuperAdmin").ToString().ToLower();
                    var is_super = p.Roles.Any(r => r == "SuperAdmin").ToString().ToLower();
                    var avatar = DefaultImages.GetUserAvatar(p.UserName, p.Gender, p.ImageUrl);
                    var nativeData = $"name={Uri.EscapeDataString(p.UserName ?? "")}&image={Uri.EscapeDataString(avatar)}&token={result.Data.Token}&is_admin={is_admin}&is_super_admin={is_super}&is_provider={p.IsProvider.ToString().ToLower()}";
                    await NotifyNativeApp("auth_success", nativeData);
                }
                else 
                {
                    await NotifyNativeApp("auth_success");
                } 
                
                return result.Data;
            }
        }
        return null;
    }

    public async Task<ApiResponse<AuthResponse>> Register(RegisterRequest registerRequest)
    {
        var response = await _httpClient.PostAsJsonAsync("v1/auth/register", registerRequest);
        var result = await response.Content.ReadFromJsonAsync<ApiResponse<AuthResponse>>();
        return result!;
    }

    public async Task Logout()
    {
        try
        {
            await _secureStorage.RemoveAsync("authToken");
            await _secureStorage.RemoveAsync("refreshToken");
            await _secureStorage.RemoveAsync("is_authenticated");
        }
        catch { }

        _appState.ClearUserState();

        ((CustomAuthenticationStateProvider)_authenticationStateProvider).MarkUserAsLoggedOut();
        _httpClient.DefaultRequestHeaders.Authorization = null;
        await NotifyNativeApp("auth_logout");
    }

    public async Task<ApiResponse<AuthResponse>> GetProfileAsync()
    {
        try 
        {
            var response = await _httpClient.GetFromJsonAsync<ApiResponse<AuthResponse>>("v1/auth/profile");
            if (response?.Success == true && response.Data != null)
            {
                var p = response.Data;
                var avatarUrl = DefaultImages.GetUserAvatar(p.UserName, p.Gender, p.ImageUrl);
                // Add cache-busting for local images so updated photos are shown immediately
                if (!string.IsNullOrEmpty(avatarUrl) && !avatarUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase) && !avatarUrl.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                {
                    var ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                    avatarUrl = avatarUrl.Contains("?") ? $"{avatarUrl}&v={ts}" : $"{avatarUrl}?v={ts}";
                }
                _appState.UpdateUserStatus(p.FullName ?? p.UserName, p.Roles.FirstOrDefault() ?? "User", p.IsProvider, avatarUrl, p.Id);
                _appState.CityId = p.CityId;
                _appState.GovernorateId = p.GovernorateId;
                _appState.PhoneNumber = p.PhoneNumber;

                // Notify native app with full profile data for UI sync (Background Refresh - no navigation)
                var roles = string.Join(",", p.Roles);
                var is_admin = p.Roles.Any(r => r == "SystemAdmin" || r == "SuperAdmin").ToString().ToLower();
                var is_super = p.Roles.Any(r => r == "SuperAdmin").ToString().ToLower();
                var avatar = avatarUrl;
                var nativeData = $"name={Uri.EscapeDataString(p.UserName ?? "")}&image={Uri.EscapeDataString(avatar)}&token={_appState.UserToken}&is_admin={is_admin}&is_super_admin={is_super}&is_provider={p.IsProvider.ToString().ToLower()}";
                
                // We use "auth_sync" to update native UI (name, avatar) WITHOUT triggering a shell navigation to Home
                _ = NotifyNativeApp("auth_sync", nativeData);
            }
            return response!;
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Unauthorized)
        {
            await Logout();
            return new ApiResponse<AuthResponse> { Success = false, Message = "Session expired. Please login again." };
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error getting profile in AuthService: {ex.Message}");
            return new ApiResponse<AuthResponse> { Success = false, Message = "Failed to load profile" };
        }
    }

    public async Task<ApiResponse<bool>> UpdateProfile(UpdateProfileRequest request)
    {
        var response = await _httpClient.PutAsJsonAsync("v1/auth/profile", request);
        var result = await response.Content.ReadFromJsonAsync<ApiResponse<bool>>();
        return result!;
    }

    public async Task<ApiResponse<bool>> ChangePassword(ChangeMyPasswordRequest request)
    {
        var response = await _httpClient.PostAsJsonAsync("v1/auth/change-password", request);
        var result = await response.Content.ReadFromJsonAsync<ApiResponse<bool>>();
        return result!;
    }

    public async Task<bool> LoginWithToken(string token, string refreshToken)
    {
        await _secureStorage.SaveAsync("authToken", token);
        await _secureStorage.SaveAsync("refreshToken", refreshToken);

        _appState.UserToken = token;

        ((CustomAuthenticationStateProvider)_authenticationStateProvider).MarkUserAsAuthenticated(token);
        
        // Fetch full profile immediately before notifying native app
        var profile = await GetProfileAsync();
        if (profile?.Success == true && profile.Data != null)
        {
            var p = profile.Data;
            if (p.Roles != null && p.Roles.Any())
            {
                var role = p.Roles.FirstOrDefault();
                _appState.UserRole = role switch
                {
                    "SuperAdmin" => "مدير خارق",
                    "SystemAdmin" => "مدير نظام",
                    _ => p.IsProvider ? "مقدم خدمة" : "عميل"
                };
            }
            if (_appState.IsAdmin)
            {
                _appState.SwitchMode(AppState.UserAppMode.Admin);
            }
            else if (p.IsProvider && !_appState.IsAdmin)
            {
                _appState.IsProviderMode = true;
            }
            var is_admin = p.Roles.Any(r => r == "SystemAdmin" || r == "SuperAdmin").ToString().ToLower();
            var is_super = p.Roles.Any(r => r == "SuperAdmin").ToString().ToLower();
            var avatar = DefaultImages.GetUserAvatar(p.UserName, p.Gender, p.ImageUrl);
            var nativeData = $"name={Uri.EscapeDataString(p.UserName ?? "")}&image={Uri.EscapeDataString(avatar)}&token={token}&is_admin={is_admin}&is_super_admin={is_super}&is_provider={p.IsProvider.ToString().ToLower()}";
            await NotifyNativeApp("auth_success", nativeData);
        }
        else
        {
            await NotifyNativeApp("auth_success");
        }

        return true;
    }

    public async Task InitializeAsync()
    {
        var token = await _secureStorage.GetAsync("authToken");
        if (!string.IsNullOrEmpty(token))
        {
            _appState.UserToken = token;
            
            // ط§ظ„ظ…ظƒظˆظ† ط§ظ„ط£طµظ„ظٹ (GetAuthenticationStateAsync) ظٹطھظˆظ„ظ‰ ط¨ط§ظ„ظپط¹ظ„ ط¨ظ†ط§ط، Auth State ظپظٹ ط§ظ„ط¨ط¯ط§ظٹط©.
            // ظ„ط§ طھظ‚ظ… ط¨ط§ط³طھط¯ط¹ط§ط، NotifyAuthenticationStateChanged ظ‡ظ†ط§ ط£ط¨ط¯ط§ظ‹!
            // ظ‡ط°ط§ ظƒط§ظ† ظٹظڈط·ظ„ظ‚ Full-App Re-render ظپظٹ ظ†ظپط³ ظ„ط­ط¸ط© First Render ظ…ظ…ط§ ظٹظڈط³ط¨ط¨ ط®ط·ط£:
            // "No element is currently associated with component"
            
            // NotifyNativeApp is no longer needed here as it's triggered during login/registration
            // and during app start we don't want to trigger a Shell navigation loop.
            // await NotifyNativeApp("auth_success");
            
            // Try to load profile in background
            _ = GetProfileAsync();
        }
    }

    public async Task<ApiResponse<bool>> ForgotPassword(ForgotPasswordRequest request)
    {
        var response = await _httpClient.PostAsJsonAsync("v1/auth/forgot-password", request);
        var result = await response.Content.ReadFromJsonAsync<ApiResponse<bool>>();
        return result!;
    }

    public async Task<ApiResponse<bool>> ResetPassword(ResetPasswordRequest request)
    {
        var response = await _httpClient.PostAsJsonAsync("v1/auth/reset-password", request);
        var result = await response.Content.ReadFromJsonAsync<ApiResponse<bool>>();
        return result!;
    }

    public async Task<ApiResponse<bool>> DeleteAccount(string? password = null)
    {
        try
        {
            var url = string.IsNullOrEmpty(password) 
                ? "v1/auth/delete-account" 
                : $"v1/auth/delete-account?password={Uri.EscapeDataString(password)}";
                
            var response = await _httpClient.DeleteAsync(url);
            var result = await response.Content.ReadFromJsonAsync<ApiResponse<bool>>();
            if (result != null && result.Success)
            {
                await Logout();
            }
            return result ?? ApiResponse<bool>.Fail("ظپط´ظ„ ط­ط°ظپ ط§ظ„ط­ط³ط§ط¨");
        }
        catch (Exception ex)
        {
            return ApiResponse<bool>.Fail($"حدث خطأ: {ex.Message}");
        }
    }

    public async Task<ApiResponse<AuthResponse>> CompletePhoneAsync(string phoneNumber)
    {
        try
        {
            var response = await _httpClient.PostAsJsonAsync("v1/auth/complete-phone", new { PhoneNumber = phoneNumber });
            var result = await response.Content.ReadFromJsonAsync<ApiResponse<AuthResponse>>();
            if (result != null && result.Success && result.Data != null)
            {
                await LoginWithToken(result.Data.Token, result.Data.RefreshToken);
            }
            return result ?? ApiResponse<AuthResponse>.Fail("فشل حفظ رقم التليفون");
        }
        catch (Exception ex)
        {
            return ApiResponse<AuthResponse>.Fail($"حدث خطأ: {ex.Message}");
        }
    }
}
