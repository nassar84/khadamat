using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Authentication;
using Khadamat.Infrastructure.Persistence;
using Khadamat.Infrastructure.Identity;
using Khadamat.Infrastructure.Features;

namespace Khadamat.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddHttpClient();
        services.AddDbContext<KhadamatDbContext>(options =>
            options.UseSqlServer(
                configuration.GetConnectionString("DefaultConnection"),
                b => b.MigrationsAssembly(typeof(KhadamatDbContext).Assembly.FullName)));

        services.AddIdentity<ApplicationUser, IdentityRole>(options => {
            options.Password.RequireDigit = false;
            options.Password.RequiredLength = 6;
            options.Password.RequireNonAlphanumeric = false;
            options.Password.RequireUppercase = false;
            options.Password.RequireLowercase = false;
            options.User.AllowedUserNameCharacters = null;
        })
        .AddEntityFrameworkStores<KhadamatDbContext>()
        .AddDefaultTokenProviders();

        
        services.AddScoped<Khadamat.Application.Interfaces.IAuthService, AuthService>();
        services.AddScoped<Khadamat.Application.Interfaces.IEmailService, Khadamat.Infrastructure.Services.EmailService>();
        services.AddScoped<Khadamat.Application.Interfaces.ISettingsService, Khadamat.Infrastructure.Services.SettingsService>();
        services.AddScoped<Khadamat.Application.Interfaces.INotificationService, Khadamat.Infrastructure.Services.NotificationService>();
        services.AddScoped<Khadamat.Application.Interfaces.IFcmPushService, Khadamat.Infrastructure.Services.FcmPushService>();
        services.AddScoped<Khadamat.Application.Interfaces.IReminderService, Khadamat.Infrastructure.Services.ReminderService>();
        services.AddScoped<Khadamat.Application.Interfaces.IMarketplaceService, Khadamat.Infrastructure.Services.MarketplaceService>();
        services.AddScoped(typeof(Khadamat.Application.Interfaces.IGenericRepository<>), typeof(Khadamat.Infrastructure.Persistence.Repositories.GenericRepository<>));
        services.AddScoped<Khadamat.Application.Interfaces.IUserService, Khadamat.Infrastructure.Identity.UserService>();

        // Image & File Storage System
        services.AddSingleton<Khadamat.Application.Interfaces.IImageStorageService, Khadamat.Infrastructure.Services.ImageStorageService>();
        services.AddScoped<Khadamat.Application.Interfaces.IAnimatedImageService, Khadamat.Infrastructure.Services.AnimatedImageService>();
        services.AddScoped<Khadamat.Application.Interfaces.IServiceCardService, Khadamat.Infrastructure.Services.ServiceCardService>();

        // Facebook Page Auto-Post Integration
        services.AddHttpClient<Khadamat.Application.Interfaces.IFacebookPostService, Khadamat.Infrastructure.Services.FacebookPostService>();

        // Advertisement & Growth System
        services.AddScoped<Khadamat.Application.Interfaces.IAdvertisementService, AdvertisementService>();
        services.AddScoped<Khadamat.Application.Interfaces.IReferralService, ReferralService>();
        services.AddScoped<Khadamat.Application.Interfaces.ITesterTrackingService, Khadamat.Infrastructure.Services.TesterTrackingService>();

        var jwtKeyManager = new Khadamat.Infrastructure.Identity.JwtKeyManager(configuration);
        services.AddSingleton<Khadamat.Infrastructure.Identity.IJwtKeyManager>(jwtKeyManager);

        services.AddAuthentication(options =>
        {
            options.DefaultAuthenticateScheme = Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerDefaults.AuthenticationScheme;
            options.DefaultChallengeScheme = Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerDefaults.AuthenticationScheme;
            options.DefaultSignInScheme = Microsoft.AspNetCore.Identity.IdentityConstants.ExternalScheme;
        })
        .AddJwtBearer(options =>
        {
            options.TokenValidationParameters = jwtKeyManager.CreateTokenValidationParameters();
        })
        .AddGoogle(options =>
        {
            options.ClientId = configuration["Authentication:Google:ClientId"]!;
            options.ClientSecret = configuration["Authentication:Google:ClientSecret"]!;
            options.SaveTokens = true;
            options.ClaimActions.MapJsonKey("picture", "picture");
        })
        .AddFacebook(options =>
        {
            options.AppId = configuration["Authentication:Facebook:AppId"]!;
            options.AppSecret = configuration["Authentication:Facebook:AppSecret"]!;
            options.SaveTokens = true;
            // Request email and public_profile permissions explicitly
            options.Scope.Add("email");
            options.Scope.Add("public_profile");
            // Ensure we request email, name, and picture fields from Graph API
            options.Fields.Add("email");
            options.Fields.Add("name");
            options.Fields.Add("picture");

            // Extract the direct CDN picture URL from Facebook's picture object
            options.ClaimActions.MapCustomJson("picture", user =>
            {
                if (user.TryGetProperty("picture", out var picture) &&
                    picture.TryGetProperty("data", out var data) &&
                    data.TryGetProperty("url", out var url))
                {
                    return url.GetString();
                }
                return null;
            });
        });

        return services;
    }
}
