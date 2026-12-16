using Khadamat.Infrastructure;
using Khadamat.Application;

using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Khadamat.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Khadamat.Infrastructure.Identity;
using Serilog;
using System.Security.Claims;

// 1. Configure Serilog for structured logging
Log.Logger = new LoggerConfiguration()
    .WriteTo.Console()
    .WriteTo.File("logs/khadamat-api-.txt", rollingInterval: RollingInterval.Day)
    .Enrich.FromLogContext()
    .CreateLogger();

try
{
    Log.Information("Starting Khadamat Web API...");

    var builder = WebApplication.CreateBuilder(args);
    builder.Configuration.AddJsonFile("appsettings.Secrets.json", optional: true, reloadOnChange: true);
    builder.Host.UseSerilog();

    // ── Khadamawy Dual-Domain Environment Resolution ─────────────────────────
    // Reads Khadamawy:ActiveEnvironment (e.g. "Current" or "Production") and
    // populates ApiSettings:WebAppBaseUrl from the matching sub-section.
    // To switch domains: change Khadamawy:ActiveEnvironment in appsettings.json
    // and restart. No source-code changes are required.
    {
        var activeEnv = builder.Configuration["Khadamawy:ActiveEnvironment"] ?? "Current";
        var webBaseUrl = builder.Configuration[$"Khadamawy:{activeEnv}:WebBaseUrl"];
        var apiBaseUrl = builder.Configuration[$"Khadamawy:{activeEnv}:ApiBaseUrl"];

        if (!string.IsNullOrWhiteSpace(webBaseUrl))
            builder.Configuration["ApiSettings:WebAppBaseUrl"] = webBaseUrl;

        // ApiBaseUrl is surfaced for future use; WebAPI serves its own routes so
        // the API base is the same host in current deployment.
        if (!string.IsNullOrWhiteSpace(apiBaseUrl))
            builder.Configuration["ApiSettings:BaseUrl"] = apiBaseUrl;

        Log.Information(
            "[KhadamawyConfig] ActiveEnvironment={Env} | WebBaseUrl={Web} | ApiBaseUrl={Api} | GooglePlayAppUrl={Play}",
            activeEnv, webBaseUrl, apiBaseUrl,
            builder.Configuration["Khadamawy:GooglePlayAppUrl"]);
    }

    // 2. Add Core services
    builder.Services.AddControllers()
        .AddJsonOptions(options =>
        {
            // TimeSpan is not natively supported by System.Text.Json.
            // Blazor WASM serializes it as "HH:mm:ss" string – add a converter
            // so the API can deserialize it correctly.
            options.JsonSerializerOptions.Converters.Add(new Khadamat.WebAPI.Infrastructure.TimeSpanJsonConverter());
        });
    builder.Services.AddEndpointsApiExplorer();
    builder.Services.AddSwaggerGen();
    builder.Services.AddSignalR();
    // Allow up to 20 MB request body to handle base64-encoded profile images (5MB raw → ~7MB base64)
    builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(o => o.MultipartBodyLengthLimit = 20_971_520);
    builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = 20_971_520);

    
    /*
    // Performance: Response Compression (Brotli/Gzip)
    builder.Services.AddResponseCompression(options => {
        options.EnableForHttps = true;
        options.Providers.Add<Microsoft.AspNetCore.ResponseCompression.BrotliCompressionProvider>();
        options.Providers.Add<Microsoft.AspNetCore.ResponseCompression.GzipCompressionProvider>();
    });
    */

    // 3. Clean Architecture Layers
    builder.Services.AddInfrastructure(builder.Configuration);
    builder.Services.AddApplication();

    // MediatR & Notification logic
    builder.Services.AddMediatR(cfg => cfg.RegisterServicesFromAssemblies(
        typeof(Khadamat.Application.DependencyInjection).Assembly,
        typeof(Khadamat.Infrastructure.DependencyInjection).Assembly
    ));
    builder.Services.AddScoped<Khadamat.Application.Interfaces.INotificationNotifier, Khadamat.WebAPI.Services.SignalRNotificationNotifier>();
    builder.Services.AddHostedService<Khadamat.WebAPI.Services.ReminderBackgroundWorker>();

    // 4. Production-Ready Authorization Policies
    builder.Services.AddAuthorization(options =>
    {
        options.AddPolicy("RequireProvider", policy => 
            policy.RequireAuthenticatedUser()
                  .RequireClaim("is_provider", "true"));

        options.AddPolicy("RequireAdmin", policy => 
            policy.RequireRole("SystemAdmin", "SuperAdmin"));
            
        options.AddPolicy("RequireSuperAdmin", policy => 
            policy.RequireRole("SuperAdmin"));
    });

    // 5. Dynamic & Secure CORS Configuration
    builder.Services.AddCors(options =>
    {
        var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? new[] { "http://localhost:5028" };
        
        options.AddPolicy("DefaultCors", policy =>
        {
            policy.WithOrigins(allowedOrigins)
                  .AllowAnyMethod()
                  .AllowAnyHeader()
                  .AllowCredentials()
                  .SetIsOriginAllowedToAllowWildcardSubdomains();
            
            if (builder.Environment.IsDevelopment())
            {
                policy.SetIsOriginAllowed(_ => true); // Extra flexibility in dev
            }
        });
    });

    var app = builder.Build();

    // Support for Bulk Import via Command Line
    if (args.Contains("--import-services"))
    {
        Log.Information("Manual Import Mode Triggered.");
        using (var scope = app.Services.CreateScope())
        {
            await Khadamat.Infrastructure.Persistence.ServiceImporter.Run(scope.ServiceProvider, "services_import_template.csv");
        }
        return;
    }

    // 6. Automatic Database Seeding & Migration Management
    using (var scope = app.Services.CreateScope())
    {
        var services = scope.ServiceProvider;
        var context = services.GetRequiredService<KhadamatDbContext>();
        var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = services.GetRequiredService<RoleManager<IdentityRole>>();

        // 1. Ensure Tester Tracking tables exist independently of EF migration state
        try
        {
            await context.Database.ExecuteSqlRawAsync(@"
                IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = 'TesterDevices')
                BEGIN
                    CREATE TABLE [dbo].[TesterDevices] (
                        [Id] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                        [DeviceIdentifier] NVARCHAR(450) NOT NULL,
                        [UserId] NVARCHAR(MAX) NULL,
                        [TesterEmail] NVARCHAR(450) NULL,
                        [TesterName] NVARCHAR(MAX) NULL,
                        [PhoneNumber] NVARCHAR(MAX) NULL,
                        [DeviceModel] NVARCHAR(MAX) NULL,
                        [OperatingSystem] NVARCHAR(MAX) NULL,
                        [IpAddress] NVARCHAR(MAX) NULL,
                        [FirstSeenAt] DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
                        [LastSeenAt] DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
                        [LastStreakDate] DATETIME2 NULL,
                        [ConsecutiveDaysStreak] INT NOT NULL DEFAULT 1,
                        [TotalActiveDays] INT NOT NULL DEFAULT 1,
                        [TargetDays] INT NOT NULL DEFAULT 14,
                        [HasMissedStreak] BIT NOT NULL DEFAULT 0,
                        [Notes] NVARCHAR(MAX) NULL,
                        [CreatedAt] DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
                        [CreatedBy] NVARCHAR(MAX) NULL,
                        [UpdatedAt] DATETIME2 NULL,
                        [UpdatedBy] NVARCHAR(MAX) NULL,
                        [IsDeleted] BIT NOT NULL DEFAULT 0,
                        [DeletedAt] DATETIME2 NULL,
                        [DeletedBy] NVARCHAR(MAX) NULL
                    );
                    CREATE UNIQUE INDEX [IX_TesterDevices_DeviceIdentifier] ON [dbo].[TesterDevices]([DeviceIdentifier]);
                    CREATE INDEX [IX_TesterDevices_TesterEmail] ON [dbo].[TesterDevices]([TesterEmail]);
                END

                IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = 'TesterActivityLogs')
                BEGIN
                    CREATE TABLE [dbo].[TesterActivityLogs] (
                        [Id] BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                        [TesterDeviceId] INT NOT NULL,
                        [DeviceIdentifier] NVARCHAR(450) NOT NULL,
                        [UserId] NVARCHAR(MAX) NULL,
                        [TesterEmail] NVARCHAR(MAX) NULL,
                        [OpenedAt] DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
                        [VisitDate] DATETIME2 NOT NULL,
                        [IpAddress] NVARCHAR(MAX) NULL,
                        [DeviceModel] NVARCHAR(MAX) NULL,
                        [OperatingSystem] NVARCHAR(MAX) NULL,
                        [IsNativeApp] BIT NOT NULL DEFAULT 0,
                        [CreatedAt] DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
                        [CreatedBy] NVARCHAR(MAX) NULL,
                        [UpdatedAt] DATETIME2 NULL,
                        [UpdatedBy] NVARCHAR(MAX) NULL,
                        [IsDeleted] BIT NOT NULL DEFAULT 0,
                        [DeletedAt] DATETIME2 NULL,
                        [DeletedBy] NVARCHAR(MAX) NULL,
                        CONSTRAINT [FK_TesterActivityLogs_TesterDevices_TesterDeviceId] FOREIGN KEY ([TesterDeviceId]) REFERENCES [dbo].[TesterDevices] ([Id]) ON DELETE CASCADE
                    );
                    CREATE INDEX [IX_TesterActivityLogs_DeviceIdentifier] ON [dbo].[TesterActivityLogs]([DeviceIdentifier]);
                    CREATE INDEX [IX_TesterActivityLogs_VisitDate] ON [dbo].[TesterActivityLogs]([VisitDate]);
                    CREATE INDEX [IX_TesterActivityLogs_TesterDeviceId] ON [dbo].[TesterActivityLogs]([TesterDeviceId]);
                END
            ");
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Could not ensure tester tables via raw SQL.");
        }

        // Ensure EnableAppSounds and Facebook Auto-Post columns exist in AppSettings
        try
        {
            await context.Database.ExecuteSqlRawAsync(@"
                IF NOT EXISTS (SELECT * FROM sys.columns WHERE object_id = OBJECT_ID(N'[AppSettings]') AND name = 'EnableAppSounds')
                BEGIN
                    ALTER TABLE [AppSettings] ADD [EnableAppSounds] BIT NOT NULL DEFAULT 1;
                END

                IF NOT EXISTS (SELECT * FROM sys.columns WHERE object_id = OBJECT_ID(N'[AppSettings]') AND name = 'FacebookAutoPostEnabled')
                BEGIN
                    ALTER TABLE [AppSettings] ADD [FacebookAutoPostEnabled] BIT NULL CONSTRAINT [DF_AppSettings_FacebookAutoPostEnabled] DEFAULT 1;
                END

                IF NOT EXISTS (SELECT * FROM sys.columns WHERE object_id = OBJECT_ID(N'[AppSettings]') AND name = 'FacebookPageId')
                BEGIN
                    ALTER TABLE [AppSettings] ADD [FacebookPageId] NVARCHAR(MAX) NULL;
                END

                IF NOT EXISTS (SELECT * FROM sys.columns WHERE object_id = OBJECT_ID(N'[AppSettings]') AND name = 'FacebookPageAccessToken')
                BEGIN
                    ALTER TABLE [AppSettings] ADD [FacebookPageAccessToken] NVARCHAR(MAX) NULL;
                END

                IF NOT EXISTS (SELECT * FROM sys.columns WHERE object_id = OBJECT_ID(N'[AppSettings]') AND name = 'FacebookPageId2')
                BEGIN
                    ALTER TABLE [AppSettings] ADD [FacebookPageId2] NVARCHAR(100) NULL;
                END

                IF NOT EXISTS (SELECT * FROM sys.columns WHERE object_id = OBJECT_ID(N'[AppSettings]') AND name = 'FacebookPageAccessToken2')
                BEGIN
                    ALTER TABLE [AppSettings] ADD [FacebookPageAccessToken2] NVARCHAR(MAX) NULL;
                END

                IF NOT EXISTS (SELECT * FROM sys.columns WHERE object_id = OBJECT_ID(N'[AppSettings]') AND name = 'MinSupportedMobileVersion')
                BEGIN
                    ALTER TABLE [AppSettings] ADD [MinSupportedMobileVersion] NVARCHAR(MAX) NULL;
                END

                IF NOT EXISTS (SELECT * FROM sys.columns WHERE object_id = OBJECT_ID(N'[AppSettings]') AND name = 'MinSupportedMobileBuild')
                BEGIN
                    ALTER TABLE [AppSettings] ADD [MinSupportedMobileBuild] INT NULL;
                END

                IF NOT EXISTS (SELECT * FROM sys.columns WHERE object_id = OBJECT_ID(N'[AppSettings]') AND name = 'LatestMobileVersion')
                BEGIN
                    ALTER TABLE [AppSettings] ADD [LatestMobileVersion] NVARCHAR(MAX) NULL;
                END

                IF NOT EXISTS (SELECT * FROM sys.columns WHERE object_id = OBJECT_ID(N'[AppSettings]') AND name = 'LatestMobileBuild')
                BEGIN
                    ALTER TABLE [AppSettings] ADD [LatestMobileBuild] INT NULL;
                END

                IF NOT EXISTS (SELECT * FROM sys.columns WHERE object_id = OBJECT_ID(N'[AppSettings]') AND name = 'IsForceUpdateEnabled')
                BEGIN
                    ALTER TABLE [AppSettings] ADD [IsForceUpdateEnabled] BIT NULL DEFAULT 0;
                END

                IF NOT EXISTS (SELECT * FROM sys.columns WHERE object_id = OBJECT_ID(N'[AppSettings]') AND name = 'ForceUpdateMessage')
                BEGIN
                    ALTER TABLE [AppSettings] ADD [ForceUpdateMessage] NVARCHAR(MAX) NULL;
                END
            ");
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Could not ensure AppSettings extended columns via raw SQL.");
        }

        // Ensure ProviderNominations table exists
        try
        {
            await context.Database.ExecuteSqlRawAsync(@"
                IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'ProviderNominations')
                BEGIN
                    CREATE TABLE [dbo].[ProviderNominations] (
                        [Id] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                        [ProviderName] NVARCHAR(200) NOT NULL,
                        [PhoneNumber] NVARCHAR(50) NOT NULL,
                        [Profession] NVARCHAR(200) NOT NULL,
                        [City] NVARCHAR(200) NULL,
                        [Notes] NVARCHAR(MAX) NULL,
                        [NominatedByUserId] NVARCHAR(450) NULL,
                        [NominatedByName] NVARCHAR(200) NULL,
                        [NominatedByPhone] NVARCHAR(50) NULL,
                        [Status] NVARCHAR(50) NOT NULL DEFAULT N'جديد',
                        [AdminNotes] NVARCHAR(MAX) NULL,
                        [ContactedAt] DATETIME2 NULL,
                        [CreatedAt] DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
                        [CreatedBy] NVARCHAR(MAX) NULL,
                        [UpdatedAt] DATETIME2 NULL,
                        [UpdatedBy] NVARCHAR(MAX) NULL,
                        [IsDeleted] BIT NOT NULL DEFAULT 0,
                        [DeletedAt] DATETIME2 NULL,
                        [DeletedBy] NVARCHAR(MAX) NULL
                    );
                    CREATE INDEX [IX_ProviderNominations_PhoneNumber] ON [dbo].[ProviderNominations]([PhoneNumber]);
                    CREATE INDEX [IX_ProviderNominations_Status] ON [dbo].[ProviderNominations]([Status]);
                    CREATE INDEX [IX_ProviderNominations_CreatedAt] ON [dbo].[ProviderNominations]([CreatedAt]);
                END
            ");
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Could not ensure ProviderNominations table via raw SQL.");
        }

        // 1.1. Ensure Menu / Catalog tables exist
        try
        {
            await context.Database.ExecuteSqlRawAsync(@"
                IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = 'ServiceMenus')
                BEGIN
                    CREATE TABLE [dbo].[ServiceMenus] (
                        [Id] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                        [ServiceId] INT NOT NULL,
                        [Description] NVARCHAR(MAX) NULL,
                        [IsActive] BIT NOT NULL DEFAULT 1,
                        [CreatedAt] DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
                        [CreatedBy] NVARCHAR(MAX) NULL,
                        [UpdatedAt] DATETIME2 NULL,
                        [UpdatedBy] NVARCHAR(MAX) NULL,
                        [IsDeleted] BIT NOT NULL DEFAULT 0,
                        [DeletedAt] DATETIME2 NULL,
                        [DeletedBy] NVARCHAR(MAX) NULL,
                        CONSTRAINT [FK_ServiceMenus_Services_ServiceId] FOREIGN KEY ([ServiceId]) REFERENCES [dbo].[Services] ([Id]) ON DELETE CASCADE
                    );
                    CREATE UNIQUE INDEX [IX_ServiceMenus_ServiceId] ON [dbo].[ServiceMenus]([ServiceId]);
                END

                IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = 'MenuCategories')
                BEGIN
                    CREATE TABLE [dbo].[MenuCategories] (
                        [Id] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                        [ServiceMenuId] INT NOT NULL,
                        [Name] NVARCHAR(MAX) NOT NULL,
                        [Description] NVARCHAR(MAX) NULL,
                        [Icon] NVARCHAR(MAX) NULL,
                        [SortOrder] INT NOT NULL DEFAULT 0,
                        [IsVisible] BIT NOT NULL DEFAULT 1,
                        [CreatedAt] DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
                        [CreatedBy] NVARCHAR(MAX) NULL,
                        [UpdatedAt] DATETIME2 NULL,
                        [UpdatedBy] NVARCHAR(MAX) NULL,
                        [IsDeleted] BIT NOT NULL DEFAULT 0,
                        [DeletedAt] DATETIME2 NULL,
                        [DeletedBy] NVARCHAR(MAX) NULL,
                        CONSTRAINT [FK_MenuCategories_ServiceMenus_ServiceMenuId] FOREIGN KEY ([ServiceMenuId]) REFERENCES [dbo].[ServiceMenus] ([Id]) ON DELETE CASCADE
                    );
                    CREATE INDEX [IX_MenuCategories_ServiceMenuId_SortOrder] ON [dbo].[MenuCategories]([ServiceMenuId], [SortOrder]);
                END

                IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = 'MenuItems')
                BEGIN
                    CREATE TABLE [dbo].[MenuItems] (
                        [Id] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                        [MenuCategoryId] INT NOT NULL,
                        [Name] NVARCHAR(MAX) NOT NULL,
                        [Description] NVARCHAR(MAX) NULL,
                        [Price] DECIMAL(18,2) NULL,
                        [DiscountedPrice] DECIMAL(18,2) NULL,
                        [DiscountLabel] NVARCHAR(MAX) NULL,
                        [IsRecommended] BIT NOT NULL DEFAULT 0,
                        [IsNew] BIT NOT NULL DEFAULT 0,
                        [IsBestSeller] BIT NOT NULL DEFAULT 0,
                        [ImageUrl] NVARCHAR(MAX) NULL,
                        [IsAvailable] BIT NOT NULL DEFAULT 1,
                        [SortOrder] INT NOT NULL DEFAULT 0,
                        [CreatedAt] DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
                        [CreatedBy] NVARCHAR(MAX) NULL,
                        [UpdatedAt] DATETIME2 NULL,
                        [UpdatedBy] NVARCHAR(MAX) NULL,
                        [IsDeleted] BIT NOT NULL DEFAULT 0,
                        [DeletedAt] DATETIME2 NULL,
                        [DeletedBy] NVARCHAR(MAX) NULL,
                        CONSTRAINT [FK_MenuItems_MenuCategories_MenuCategoryId] FOREIGN KEY ([MenuCategoryId]) REFERENCES [dbo].[MenuCategories] ([Id]) ON DELETE CASCADE
                    );
                    CREATE INDEX [IX_MenuItems_MenuCategoryId_SortOrder] ON [dbo].[MenuItems]([MenuCategoryId], [SortOrder]);
                END

                IF COL_LENGTH('dbo.MenuItems', 'SizesJson') IS NULL
                BEGIN
                    ALTER TABLE [dbo].[MenuItems] ADD [SizesJson] NVARCHAR(MAX) NULL;
                END

                IF COL_LENGTH('dbo.MainCategories', 'DefaultInteractionMode') IS NULL
                BEGIN
                    ALTER TABLE [dbo].[MainCategories] ADD [DefaultInteractionMode] INT NULL;
                END

                IF COL_LENGTH('dbo.Categories', 'DefaultInteractionMode') IS NULL
                BEGIN
                    ALTER TABLE [dbo].[Categories] ADD [DefaultInteractionMode] INT NULL;
                END

                IF COL_LENGTH('dbo.Services', 'InteractionMode') IS NULL
                BEGIN
                    ALTER TABLE [dbo].[Services] ADD [InteractionMode] INT NULL;
                END

                IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = 'MenuItemOffers')
                BEGIN
                    CREATE TABLE [dbo].[MenuItemOffers] (
                        [Id] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                        [MenuItemId] INT NOT NULL,
                        [OfferTitle] NVARCHAR(MAX) NOT NULL,
                        [StartsAt] DATETIME2 NULL,
                        [ExpiresAt] DATETIME2 NULL,
                        [MaxQuantity] INT NULL,
                        [QuantitySold] INT NOT NULL DEFAULT 0,
                        [IsActive] BIT NOT NULL DEFAULT 1,
                        [CreatedAt] DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
                        [CreatedBy] NVARCHAR(MAX) NULL,
                        [UpdatedAt] DATETIME2 NULL,
                        [UpdatedBy] NVARCHAR(MAX) NULL,
                        [IsDeleted] BIT NOT NULL DEFAULT 0,
                        [DeletedAt] DATETIME2 NULL,
                        [DeletedBy] NVARCHAR(MAX) NULL,
                        CONSTRAINT [FK_MenuItemOffers_MenuItems_MenuItemId] FOREIGN KEY ([MenuItemId]) REFERENCES [dbo].[MenuItems] ([Id]) ON DELETE CASCADE
                    );
                    CREATE UNIQUE INDEX [IX_MenuItemOffers_MenuItemId] ON [dbo].[MenuItemOffers]([MenuItemId]);
                END

                IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = 'Orders')
                BEGIN
                    CREATE TABLE [dbo].[Orders] (
                        [Id] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                        [ServiceId] INT NOT NULL,
                        [CustomerUserId] NVARCHAR(450) NULL,
                        [CustomerName] NVARCHAR(150) NOT NULL,
                        [CustomerPhone] NVARCHAR(50) NOT NULL,
                        [DeliveryAddress] NVARCHAR(500) NULL,
                        [Notes] NVARCHAR(1000) NULL,
                        [TotalAmount] DECIMAL(18,2) NOT NULL DEFAULT 0,
                        [Status] INT NOT NULL DEFAULT 0,
                        [CreatedAt] DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
                        [CreatedBy] NVARCHAR(MAX) NULL,
                        [UpdatedAt] DATETIME2 NULL,
                        [UpdatedBy] NVARCHAR(MAX) NULL,
                        [IsDeleted] BIT NOT NULL DEFAULT 0,
                        [DeletedAt] DATETIME2 NULL,
                        [DeletedBy] NVARCHAR(MAX) NULL,
                        CONSTRAINT [FK_Orders_Services_ServiceId] FOREIGN KEY ([ServiceId]) REFERENCES [dbo].[Services] ([Id]) ON DELETE CASCADE
                    );
                    CREATE INDEX [IX_Orders_ServiceId] ON [dbo].[Orders]([ServiceId]);
                    CREATE INDEX [IX_Orders_CustomerUserId] ON [dbo].[Orders]([CustomerUserId]);
                    CREATE INDEX [IX_Orders_CreatedAt] ON [dbo].[Orders]([CreatedAt]);
                END

                IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = 'OrderItems')
                BEGIN
                    CREATE TABLE [dbo].[OrderItems] (
                        [Id] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                        [OrderId] INT NOT NULL,
                        [MenuItemId] INT NOT NULL,
                        [ItemName] NVARCHAR(200) NOT NULL,
                        [UnitPrice] DECIMAL(18,2) NOT NULL DEFAULT 0,
                        [Quantity] INT NOT NULL DEFAULT 1,
                        [SubTotal] DECIMAL(18,2) NOT NULL DEFAULT 0,
                        [Notes] NVARCHAR(500) NULL,
                        [CreatedAt] DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
                        [CreatedBy] NVARCHAR(MAX) NULL,
                        [UpdatedAt] DATETIME2 NULL,
                        [UpdatedBy] NVARCHAR(MAX) NULL,
                        [IsDeleted] BIT NOT NULL DEFAULT 0,
                        [DeletedAt] DATETIME2 NULL,
                        [DeletedBy] NVARCHAR(MAX) NULL,
                        CONSTRAINT [FK_OrderItems_Orders_OrderId] FOREIGN KEY ([OrderId]) REFERENCES [dbo].[Orders] ([Id]) ON DELETE CASCADE
                    );
                    CREATE INDEX [IX_OrderItems_OrderId] ON [dbo].[OrderItems]([OrderId]);
                END
            ");
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Could not ensure Menu and Order tables via raw SQL.");
        }

        // Sync existing users' UserName to their normalized PhoneNumber if not already set
        try
        {
            var usersToSync = await context.Users
                .Where(u => !u.IsDeleted && !string.IsNullOrEmpty(u.PhoneNumber))
                .ToListAsync();

            var takenUserNames = new HashSet<string>(
                await context.Users
                    .Where(u => u.NormalizedUserName != null)
                    .Select(u => u.NormalizedUserName!)
                    .ToListAsync(),
                StringComparer.OrdinalIgnoreCase);

            int updatedUserNamesCount = 0;
            foreach (var u in usersToSync)
            {
                var normPhone = Khadamat.Domain.Common.PhoneNumberHelper.NormalizeDigits(u.PhoneNumber);
                if (string.IsNullOrWhiteSpace(normPhone)) continue;

                var targetNorm = normPhone.ToUpperInvariant();
                if (string.Equals(u.UserName, normPhone, StringComparison.Ordinal) &&
                    string.Equals(u.NormalizedUserName, targetNorm, StringComparison.Ordinal))
                {
                    continue;
                }

                if (takenUserNames.Contains(targetNorm) && !string.Equals(u.NormalizedUserName, targetNorm, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!string.IsNullOrEmpty(u.NormalizedUserName))
                {
                    takenUserNames.Remove(u.NormalizedUserName);
                }

                u.UserName = normPhone;
                u.NormalizedUserName = targetNorm;
                u.PhoneNumber = normPhone;
                takenUserNames.Add(targetNorm);
                updatedUserNamesCount++;
            }

            if (updatedUserNamesCount > 0)
            {
                await context.SaveChangesAsync();
                Log.Information("Synced UserName to PhoneNumber for {Count} existing users.", updatedUserNamesCount);
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Could not sync UserName to PhoneNumber for existing users.");
        }

        // Ensure "الفنون والتصميم الإبداعي" (Arts & Creative Design) category exists idempotently
        try
        {
            await context.Database.ExecuteSqlRawAsync(@"
                DECLARE @MainCatId INT;
                SELECT @MainCatId = Id FROM [dbo].[MainCategories] WHERE [Name] = N'الفنون والتصميم الإبداعي';

                IF @MainCatId IS NULL
                BEGIN
                    DECLARE @MaxOrder INT;
                    SELECT @MaxOrder = ISNULL(MAX([Order]), 11) FROM [dbo].[MainCategories] WHERE [Order] < 90;

                    INSERT INTO [dbo].[MainCategories] ([Name], [Icon], [ImageUrl], [Color], [Order], [CreatedAt], [IsDeleted])
                    VALUES (N'الفنون والتصميم الإبداعي', N'fa-solid fa-palette', N'arts-creative-design.webp', N'#8b5cf6', @MaxOrder + 1, SYSUTCDATETIME(), 0);

                    SET @MainCatId = SCOPE_IDENTITY();
                END
                ELSE
                BEGIN
                    UPDATE [dbo].[MainCategories]
                    SET [ImageUrl] = N'arts-creative-design.webp',
                        [Icon] = N'fa-solid fa-palette',
                        [Color] = N'#8b5cf6',
                        [UpdatedAt] = SYSUTCDATETIME()
                    WHERE [Id] = @MainCatId;
                END

                IF @MainCatId IS NOT NULL
                BEGIN
                    DECLARE @CatId INT;
                    SELECT @CatId = Id FROM [dbo].[Categories] WHERE [MainCategoryId] = @MainCatId AND [Name] = N'التصميمات والأعمال الإبداعية';

                    IF @CatId IS NULL
                    BEGIN
                        INSERT INTO [dbo].[Categories] ([MainCategoryId], [Name], [ImageUrl], [DisplayOrder], [CreatedAt], [IsDeleted])
                        VALUES (@MainCatId, N'التصميمات والأعمال الإبداعية', N'creative-designs-works.webp', 1, SYSUTCDATETIME(), 0);
                    END
                    ELSE
                    BEGIN
                        UPDATE [dbo].[Categories]
                        SET [ImageUrl] = N'creative-designs-works.webp',
                            [UpdatedAt] = SYSUTCDATETIME()
                        WHERE [Id] = @CatId;
                    END
                END
            ");
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Could not ensure Arts & Creative Design categories via raw SQL.");
        }

        // Ensure system icons are present in storage
        try
        {
            var imgStorage = services.GetService<Khadamat.Application.Interfaces.IImageStorageService>();
            var env = services.GetService<IWebHostEnvironment>();
            if (imgStorage != null && env != null)
            {
                var sysIconsFolder = Path.Combine(env.WebRootPath, "images", "system_icons");
                if (Directory.Exists(sysIconsFolder))
                {
                    var mainCatIcon = Path.Combine(sysIconsFolder, "arts-creative-design.webp");
                    var catIcon = Path.Combine(sysIconsFolder, "creative-designs-works.webp");

                    if (File.Exists(mainCatIcon))
                    {
                        var dest1 = Path.Combine(imgStorage.GetFolderPath("maincategories"), "arts-creative-design.webp");
                        if (!File.Exists(dest1)) File.Copy(mainCatIcon, dest1, true);
                        var destLocal1 = Path.Combine(env.WebRootPath, "images", "maincategories", "arts-creative-design.webp");
                        Directory.CreateDirectory(Path.GetDirectoryName(destLocal1)!);
                        if (!File.Exists(destLocal1)) File.Copy(mainCatIcon, destLocal1, true);
                    }

                    if (File.Exists(catIcon))
                    {
                        var dest2 = Path.Combine(imgStorage.GetFolderPath("categories"), "creative-designs-works.webp");
                        if (!File.Exists(dest2)) File.Copy(catIcon, dest2, true);
                        var destLocal2 = Path.Combine(env.WebRootPath, "images", "categories", "creative-designs-works.webp");
                        Directory.CreateDirectory(Path.GetDirectoryName(destLocal2)!);
                        if (!File.Exists(destLocal2)) File.Copy(catIcon, destLocal2, true);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Could not copy system icons to image storage.");
        }

        // 2. Run migrations
        try
        {
            await context.Database.ExecuteSqlRawAsync(@"
                IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('AspNetUsers') AND name = 'WhatsApp')
                    ALTER TABLE [dbo].[AspNetUsers] ADD [WhatsApp] nvarchar(max) NULL;
                IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('Services') AND name = 'FacebookVideoUrl')
                    ALTER TABLE [dbo].[Services] ADD [FacebookVideoUrl] nvarchar(max) NULL;
                IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'ServiceCategoryLinks')
                BEGIN
                    CREATE TABLE [dbo].[ServiceCategoryLinks] (
                        [Id] int IDENTITY(1,1) NOT NULL PRIMARY KEY,
                        [ServiceId] int NOT NULL,
                        [MainCategoryId] int NULL,
                        [CategoryId] int NULL,
                        [SubCategoryId] int NULL,
                        [CreatedAt] datetime2 NOT NULL DEFAULT GETUTCDATE(),
                        [CreatedBy] nvarchar(max) NULL,
                        [UpdatedAt] datetime2 NULL,
                        [UpdatedBy] nvarchar(max) NULL,
                        [IsDeleted] bit NOT NULL DEFAULT 0,
                        [DeletedAt] datetime2 NULL,
                        [DeletedBy] nvarchar(max) NULL,
                        CONSTRAINT [FK_ServiceCategoryLinks_Services_ServiceId] FOREIGN KEY ([ServiceId]) REFERENCES [dbo].[Services] ([Id]) ON DELETE CASCADE
                    );
                    CREATE INDEX [IX_ServiceCategoryLinks_ServiceId] ON [dbo].[ServiceCategoryLinks] ([ServiceId]);
                END

                UPDATE [dbo].[AppSettings]
                SET [GooglePlayUrl] = N'https://play.google.com/store/apps/details?id=com.nassar84.khadamawy'
                WHERE [GooglePlayUrl] IS NULL OR [GooglePlayUrl] = '' OR [GooglePlayUrl] NOT LIKE '%play.google.com%';

                UPDATE [dbo].[AppSettings]
                SET [AppShareUrl] = N'https://play.google.com/store/apps/details?id=com.nassar84.khadamawy'
                WHERE [AppShareUrl] IS NULL OR [AppShareUrl] = '' OR [AppShareUrl] LIKE '%.apk';

                UPDATE [dbo].[AppSettings]
                SET [ApkFilename] = N'خدماوي | Khadamawy.apk'
                WHERE [ApkFilename] IS NULL OR [ApkFilename] = '' OR [ApkFilename] LIKE '%ط®ط¯%';

                -- Ensure all providers have an active subscription
                INSERT INTO [ProviderSubscriptions] ([ProviderId], [PlanId], [StartDate], [EndDate], [IsActive], [CreatedAt], [IsDeleted])
                SELECT p.Id, 1, SYSUTCDATETIME(), DATEADD(day, 90, SYSUTCDATETIME()), 1, SYSUTCDATETIME(), 0
                FROM [ProviderProfiles] p
                WHERE p.SubscriptionId IS NULL;

                UPDATE p
                SET p.SubscriptionId = s.Id
                FROM [ProviderProfiles] p
                INNER JOIN [ProviderSubscriptions] s ON s.ProviderId = p.Id AND s.IsDeleted = 0
                WHERE p.SubscriptionId IS NULL;

                -- Ensure government provider (Provider 17 / Government services) has a permanent subscription
                UPDATE s
                SET s.EndDate = '2099-12-31 23:59:59', s.IsActive = 1
                FROM [ProviderSubscriptions] s
                INNER JOIN [ProviderProfiles] p ON s.ProviderId = p.Id
                WHERE p.Id = 17 OR p.BusinessName LIKE N'%حكوم%';
            ");
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Could not ensure default GooglePlayUrl / AppShareUrl in AppSettings.");
        }

        // 3. Run seeding
        try
        {
            await KhadamatDbContextSeed.SeedAsync(context, userManager, roleManager);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "An error occurred during database seeding.");
        }
    }

    // 7. Middlewares & Routing Strategy
    if (app.Environment.IsDevelopment())
    {
        app.UseSwagger();
        app.UseSwaggerUI();
    }
    else
    {
        // Enforce HTTPS in production
        app.UseHsts();
        app.UseHttpsRedirection();
    }

    // app.UseResponseCompression();
    
    // Global Error Handling (Standardized)
    app.UseExceptionHandler(exceptionHandlerApp =>
    {
        exceptionHandlerApp.Run(async context =>
        {
            var exceptionHandlerPathFeature = context.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerPathFeature>();
            var ex = exceptionHandlerPathFeature?.Error;
            if (ex != null)
            {
                Log.Error(ex, "HTTP 500 Unhandled Exception on path: {Path}", context.Request.Path);
            }

            context.Response.StatusCode = 500;
            context.Response.ContentType = "application/json";
            var showDetails = app.Environment.IsDevelopment() || app.Configuration.GetValue<bool>("ShowDetailedErrors", true);
            await context.Response.WriteAsJsonAsync(new { 
                Error = "An internal server error occurred.", 
                Details = showDetails ? (ex?.Message ?? "No exception details") : null,
                StackTrace = showDetails ? ex?.StackTrace : null
            });
        });
    });

    app.UseDefaultFiles();

    // Configure Static Files to allow .apk downloads and .webp
    var provider = new Microsoft.AspNetCore.StaticFiles.FileExtensionContentTypeProvider();
    provider.Mappings[".apk"] = "application/vnd.android.package-archive";
    provider.Mappings[".webp"] = "image/webp";
    provider.Mappings[".ico"] = "image/x-icon";
    // Required for Digital Asset Links (TWA / Google Play Store)
    provider.Mappings[".json"] = "application/json";

    // Serve .well-known/assetlinks.json for TWA (Trusted Web Activity) verification
    var wellKnownDir = !string.IsNullOrEmpty(app.Environment.WebRootPath)
        ? System.IO.Path.Combine(app.Environment.WebRootPath, ".well-known")
        : System.IO.Path.Combine(app.Environment.ContentRootPath, "wwwroot", ".well-known");

    if (System.IO.Directory.Exists(wellKnownDir))
    {
        app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(wellKnownDir),
            RequestPath = "/.well-known",
            ContentTypeProvider = provider,
            ServeUnknownFileTypes = true
        });
    }

    // Auto-rewrite category image requests (.png / .jpg) to .webp when the .webp file exists on disk
    app.Use(async (context, next) =>
    {
        var path = context.Request.Path.Value;
        if (!string.IsNullOrEmpty(path) &&
            (path.StartsWith("/images/categories/", StringComparison.OrdinalIgnoreCase) ||
             path.StartsWith("/images/maincategories/", StringComparison.OrdinalIgnoreCase) ||
             path.StartsWith("/images/subcategories/", StringComparison.OrdinalIgnoreCase) ||
             path.StartsWith("/images/defaults/", StringComparison.OrdinalIgnoreCase)))
        {
            if (path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase))
            {
                var webpPath = System.IO.Path.ChangeExtension(path, ".webp");
                var imgStorage = context.RequestServices.GetRequiredService<Khadamat.Application.Interfaces.IImageStorageService>();
                var relativeImgPath = webpPath.Substring("/images/".Length).Replace('/', System.IO.Path.DirectorySeparatorChar);
                var physicalPath = System.IO.Path.Combine(imgStorage.RootImagesPath, relativeImgPath);
                if (System.IO.File.Exists(physicalPath))
                {
                    context.Request.Path = webpPath;
                }
                else
                {
                    var env = context.RequestServices.GetRequiredService<IWebHostEnvironment>();
                    var fallbackPath = System.IO.Path.Combine(env.WebRootPath ?? "", webpPath.TrimStart('/').Replace('/', System.IO.Path.DirectorySeparatorChar));
                    if (System.IO.File.Exists(fallbackPath))
                    {
                        context.Request.Path = webpPath;
                    }
                }
            }
        }
        await next();
    });
    
    // Smart Caching Middleware for Blazor WASM & Static Assets
    app.Use(async (context, next) =>
    {
        context.Response.OnStarting(() =>
        {
            var path = context.Request.Path.Value ?? string.Empty;

            // 1. Critical: Never cache HTML files, root, blazor.boot.json, service-worker, or APIs
            if (string.IsNullOrEmpty(path) ||
                path.Equals("/", StringComparison.Ordinal) ||
                path.EndsWith(".html", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith("blazor.boot.json", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith("service-worker.js", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith("/v1/", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase))
            {
                context.Response.Headers["Cache-Control"] = "no-cache, no-store, must-revalidate";
                context.Response.Headers["Pragma"] = "no-cache";
                context.Response.Headers["Expires"] = "0";
            }
            // 2. Aggressively cache immutable Blazor framework binaries (_framework/*.wasm, *.dll, etc.)
            else if (path.StartsWith("/_framework/", StringComparison.OrdinalIgnoreCase))
            {
                context.Response.Headers["Cache-Control"] = "public, max-age=31536000, immutable";
            }
            // 3. Cache static assets (images, css, js, fonts) for 30 days
            else if (path.StartsWith("/images/", StringComparison.OrdinalIgnoreCase) ||
                     path.StartsWith("/css/", StringComparison.OrdinalIgnoreCase) ||
                     path.StartsWith("/js/", StringComparison.OrdinalIgnoreCase) ||
                     path.StartsWith("/fonts/", StringComparison.OrdinalIgnoreCase) ||
                     path.EndsWith(".css", StringComparison.OrdinalIgnoreCase) ||
                     path.EndsWith(".js", StringComparison.OrdinalIgnoreCase) ||
                     path.EndsWith(".webp", StringComparison.OrdinalIgnoreCase) ||
                     path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
                     path.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ||
                     path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase) ||
                     path.EndsWith(".woff2", StringComparison.OrdinalIgnoreCase))
            {
                context.Response.Headers["Cache-Control"] = "public, max-age=2592000";
            }

            return Task.CompletedTask;
        });

        await next();
    });

    // Serve uploaded images from permanent external storage directory if configured
    var imageStorage = app.Services.GetRequiredService<Khadamat.Application.Interfaces.IImageStorageService>();
    if (imageStorage.IsExternalStorageConfigured)
    {
        app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(imageStorage.RootImagesPath),
            RequestPath = "/images",
            ContentTypeProvider = provider,
            OnPrepareResponse = ctx =>
            {
                ctx.Context.Response.Headers.Append("Access-Control-Allow-Origin", "*");
                ctx.Context.Response.Headers.Append("Access-Control-Allow-Headers", "Origin, X-Requested-With, Content-Type, Accept");
            }
        });

        app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(imageStorage.RootImagesPath),
            RequestPath = "/KhadamawyImages",
            ContentTypeProvider = provider,
            OnPrepareResponse = ctx =>
            {
                ctx.Context.Response.Headers.Append("Access-Control-Allow-Origin", "*");
                ctx.Context.Response.Headers.Append("Access-Control-Allow-Headers", "Origin, X-Requested-With, Content-Type, Accept");
            }
        });
    }

    app.UseBlazorFrameworkFiles();
    app.UseStaticFiles(new StaticFileOptions
    {
        ContentTypeProvider = provider,
        OnPrepareResponse = ctx =>
        {
            ctx.Context.Response.Headers.Append("Access-Control-Allow-Origin", "*");
            ctx.Context.Response.Headers.Append("Access-Control-Allow-Headers", "Origin, X-Requested-With, Content-Type, Accept");
        }
    });

    app.UseCors("DefaultCors");

    app.UseAuthentication();
    app.UseAuthorization();

    // Support for hosting in sub-directory /api
    app.MapControllers();
    app.MapHub<Khadamat.WebAPI.Hubs.NotificationHub>("/notificationHub");
    app.MapHub<Khadamat.WebAPI.Hubs.ChatHub>("/chatHub");

    // Bot Redirect Middleware for Social Sharing
    app.Use(async (context, next) =>
    {
        var path = context.Request.Path.Value;
        if (path != null && path.StartsWith("/service/", StringComparison.OrdinalIgnoreCase))
        {
            var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length == 2 && segments[0].Equals("service", StringComparison.OrdinalIgnoreCase) && int.TryParse(segments[1], out var serviceId))
            {
                var userAgent = context.Request.Headers["User-Agent"].ToString().ToLower();
                var isBot = userAgent.Contains("bot") || 
                            userAgent.Contains("crawler") || 
                            userAgent.Contains("spider") || 
                            userAgent.Contains("scraper") || 
                            userAgent.Contains("facebookexternalhit") || 
                            userAgent.Contains("facebot") || 
                            userAgent.Contains("twitterbot") || 
                            userAgent.Contains("whatsapp") || 
                            userAgent.Contains("telegram");

                if (isBot)
                {
                    context.Response.Redirect($"/share/service/{serviceId}");
                    return;
                }
            }
        }
        await next();
    });

    // Version check endpoint
    app.MapGet("/version", () => Results.Ok(new { version = "v2.0.0-fix", date = "2026-06-26", note = "لو شايف ده يبقى التعديلات وصلت" }));

    // Global Store Redirection for any app download URL
    const string googlePlayAppUrl = "https://play.google.com/store/apps/details?id=com.nassar84.khadamawy";
    app.MapGet("/download", () => Results.Redirect(googlePlayAppUrl, permanent: false));
    app.MapGet("/downloads", () => Results.Redirect(googlePlayAppUrl, permanent: false));
    app.MapGet("/app", () => Results.Redirect(googlePlayAppUrl, permanent: false));
    app.MapGet("/get-app", () => Results.Redirect(googlePlayAppUrl, permanent: false));

    // Dedicated APK & Downloads handler to support all variants or fallback directly to Google Play Store
    app.MapGet("/downloads/{*fileName}", (string fileName, IWebHostEnvironment env) =>
    {
        var decoded = System.Net.WebUtility.UrlDecode(fileName ?? "").Trim().TrimStart('/', '\\');
        var webRoot = env.WebRootPath ?? Path.Combine(Directory.GetCurrentDirectory(), "wwwroot");
        var downloadsDir = Path.Combine(webRoot, "downloads");

        if (!Directory.Exists(downloadsDir))
        {
            return Results.Redirect(googlePlayAppUrl, permanent: false);
        }

        string? filePath = null;
        if (!string.IsNullOrEmpty(decoded))
        {
            var directPath = Path.Combine(downloadsDir, decoded);
            if (File.Exists(directPath))
            {
                filePath = directPath;
            }
        }

        // If not found directly and it's an APK request (or empty)
        if (filePath == null && (string.IsNullOrEmpty(decoded) || decoded.EndsWith(".apk", StringComparison.OrdinalIgnoreCase)))
        {
            // Search in order of preference
            var candidateNames = new[] { "khadamat.apk", "Khadamawy.apk", "خدماوى.apk", "app.apk" };
            foreach (var cand in candidateNames)
            {
                var candPath = Path.Combine(downloadsDir, cand);
                if (File.Exists(candPath))
                {
                    filePath = candPath;
                    break;
                }
            }

            // Fallback: search for any .apk in downloads directory
            if (filePath == null)
            {
                filePath = Directory.GetFiles(downloadsDir, "*.apk").FirstOrDefault();
            }
        }

        if (filePath != null && File.Exists(filePath))
        {
            var isApk = filePath.EndsWith(".apk", StringComparison.OrdinalIgnoreCase);
            var contentType = isApk ? "application/vnd.android.package-archive" : "application/octet-stream";
            // The file always downloads to the user's mobile/device named "خدماوى.apk"
            var downloadName = isApk ? "خدماوى.apk" : Path.GetFileName(filePath);
            return Results.File(filePath, contentType, downloadName, enableRangeProcessing: true);
        }

        return Results.Redirect(googlePlayAppUrl, permanent: false);
    });

    // SPA Fallback with strict no-cache headers
    app.MapFallbackToFile("index.html", new StaticFileOptions
    {
        OnPrepareResponse = ctx =>
        {
            ctx.Context.Response.Headers["Cache-Control"] = "no-cache, no-store, must-revalidate";
            ctx.Context.Response.Headers["Pragma"] = "no-cache";
            ctx.Context.Response.Headers["Expires"] = "0";
        }
    });

    app.Run();
}
catch (Exception ex) when (ex.GetType().Name != "HostAbortedException")
{
    Log.Fatal(ex, "Host terminated unexpectedly");
}
finally
{
    Log.CloseAndFlush();
}

