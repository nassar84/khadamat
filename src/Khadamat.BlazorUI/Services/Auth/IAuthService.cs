using Khadamat.Application.DTOs;
using Khadamat.Application.Common.Models;

namespace Khadamat.BlazorUI.Services.Auth;

public interface IAuthService
{
    Task<AuthResponse?> Login(LoginRequest loginRequest);
    Task<Khadamat.Application.Common.Models.ApiResponse<AuthResponse>> Register(RegisterRequest registerRequest);
    Task Logout();
    Task<Khadamat.Application.Common.Models.ApiResponse<AuthResponse>> GetProfileAsync();
    Task<Khadamat.Application.Common.Models.ApiResponse<bool>> UpdateProfile(UpdateProfileRequest request);
    Task<Khadamat.Application.Common.Models.ApiResponse<bool>> ChangePassword(ChangeMyPasswordRequest request);
    Task<bool> LoginWithToken(string token, string refreshToken);
    Task InitializeAsync();
    Task<ApiResponse<bool>> ForgotPassword(ForgotPasswordRequest request);
    Task<ApiResponse<bool>> ResetPassword(ResetPasswordRequest request);
    Task<ApiResponse<bool>> DeleteAccount(string? password = null);
    Task<ApiResponse<AuthResponse>> CompletePhoneAsync(string phoneNumber);
}
