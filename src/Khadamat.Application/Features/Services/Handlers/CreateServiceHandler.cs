using MediatR;
using System.Threading;
using System.Threading.Tasks;
using Khadamat.Domain.Common;
using Khadamat.Domain.Entities;
using Khadamat.Application.Interfaces;
using Khadamat.Application.Common.Helpers;
using System;
using System.Linq;

namespace Khadamat.Application.Features.Services.Handlers;

public class CreateServiceHandler : IRequestHandler<Commands.CreateServiceCommand, int>
{
    private readonly IGenericRepository<Service> _serviceRepository;
    private readonly IGenericRepository<ProviderProfile> _providerRepository;
    private readonly IAuthService _authService;
    private readonly IGenericRepository<SubscriptionPlan> _planRepository;
    private readonly IGenericRepository<ProviderSubscription> _subRepository;
    private readonly IGenericRepository<Category> _categoryRepository;
    private readonly IGenericRepository<SubCategory> _subCategoryRepository;
    private readonly IGenericRepository<ServiceImage> _imageRepository;
    private readonly IGenericRepository<ServiceCategoryLink> _categoryLinkRepository;
    private readonly INotificationService _notificationService;

    public CreateServiceHandler(
        IGenericRepository<Service> serviceRepository,
        IGenericRepository<ProviderProfile> providerRepository,
        IAuthService authService,
        IGenericRepository<SubscriptionPlan> planRepository,
        IGenericRepository<ProviderSubscription> subRepository,
        IGenericRepository<Category> categoryRepository,
        IGenericRepository<SubCategory> subCategoryRepository,
        IGenericRepository<ServiceImage> imageRepository,
        IGenericRepository<ServiceCategoryLink> categoryLinkRepository,
        INotificationService notificationService)
    {
        _serviceRepository = serviceRepository;
        _providerRepository = providerRepository;
        _authService = authService;
        _planRepository = planRepository;
        _subRepository = subRepository;
        _categoryRepository = categoryRepository;
        _subCategoryRepository = subCategoryRepository;
        _imageRepository = imageRepository;
        _categoryLinkRepository = categoryLinkRepository;
        _notificationService = notificationService;
    }

    public async Task<int> Handle(Commands.CreateServiceCommand request, CancellationToken cancellationToken)
    {
        bool isClinic = await IsClinicCategoryAsync(request.CategoryId, request.SubCategoryId);
        string formattedTitle = ClinicServiceHelper.FormatDoctorNameIfNeeded(request.Title, isClinic);

        // 1. Ensure Provider Profile exists (Required by FK)
        ProviderProfile? provider = null;
        if (request.ProviderProfileId.HasValue && request.ProviderProfileId.Value > 0)
        {
            provider = await _providerRepository.GetByIdAsync(request.ProviderProfileId.Value);
        }

        if (provider == null)
        {
            provider = await _providerRepository.GetAsync(p => p.UserId == request.UserId);
        }
        
        if (provider == null)
        {
            // Create a new Provider Profile explicitly
            provider = new ProviderProfile 
            {
                UserId = request.UserId,
                BusinessName = formattedTitle,
                Bio = !string.IsNullOrEmpty(request.Description) && request.Description.Length > 200 
                      ? request.Description.Substring(0, 200) 
                      : request.Description,
                ContactNumber = PhoneNumberHelper.NormalizeDigits(request.Phone1) ?? string.Empty,
                CityId = request.CityId,
                Location = request.Address ?? string.Empty,
                Verified = request.AutoApprove // Auto-verify if requested by Admin/SuperAdmin
            };
            
            // Set image if available
            if (request.Images != null && request.Images.Any())
            {
                provider.Photo = request.Images.First();
            }

            await _providerRepository.AddAsync(provider);
            
            // Mark user as provider in Identity System
            await _authService.SetUserIsProviderAsync(request.UserId, true);
        }

        // 1.1 Ensure Provider has an active Subscription (Free Plan - 90 days default)
        if (provider.SubscriptionId == null)
        {
            try
            {
                var freePlans = await _planRepository.GetPagedAsync(1, 1, filter: p => p.Price == 0);
                var freePlan = freePlans.FirstOrDefault() ?? (await _planRepository.GetPagedAsync(1, 1)).FirstOrDefault();

                if (freePlan != null)
                {
                    int duration = freePlan.DurationInDays > 0 ? freePlan.DurationInDays : 90;
                    var newSub = new ProviderSubscription(provider.Id, freePlan.Id, duration);
                    await _subRepository.AddAsync(newSub);
                    provider.SubscriptionId = newSub.Id;
                    await _providerRepository.UpdateAsync(provider);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[CreateServiceHandler] Could not auto-assign free subscription: {ex.Message}");
            }
        }

        int? effectiveCategoryId = request.CategoryId;
        if (!effectiveCategoryId.HasValue && !request.SubCategoryId.HasValue && request.MainCategoryId.HasValue)
        {
            var mainCategories = await _categoryRepository.ListAsync(c => c.MainCategoryId == request.MainCategoryId.Value);
            effectiveCategoryId = mainCategories
                .OrderBy(c => c.DisplayOrder)
                .FirstOrDefault()?.Id;
        }

        if (effectiveCategoryId.HasValue == false && request.SubCategoryId.HasValue == false)
            throw new Exception("Service must belong to a Category or SubCategory");

        string effectiveDescription = !string.IsNullOrWhiteSpace(request.Description)
            ? request.Description.Trim()
            : $"خدمة {formattedTitle} متوفرة بجودة واحترافية.";

        string effectiveAddress = !string.IsNullOrWhiteSpace(request.Address)
            ? request.Address.Trim()
            : (!string.IsNullOrWhiteSpace(request.Location) ? request.Location.Trim() : "المدينة");

        // 2. Create Service Entity using Rich Domain Constructor
        var service = new Service(
            request.SubCategoryId,
            effectiveCategoryId,
            request.CityId,
            formattedTitle,
            effectiveDescription,
            effectiveAddress,
            provider.Id, // ProviderProfileId
            provider.UserId ?? request.UserId // UserCreated
        );

        // Update additional details
        service.UpdateDetails(
            formattedTitle,
            effectiveDescription,
            effectiveAddress,
            request.Price,
            request.Phone1,
            request.Phone2,
            request.WhatsApp,
            request.Facebook,
            request.Telegram,
            request.WorkDays,
            request.WorkHours,
            request.Specialization,
            request.SpecializationId
        );
        service.SetFacebookVideoUrl(request.FacebookVideoUrl);

        // Set main image if provided
        if (request.Images != null && request.Images.Any())
        {
            service.SetImage(request.Images.First());
        }

        // Auto-approve if requested by Admin/SuperAdmin
        if (request.AutoApprove)
        {
            service.Approve("تم النشر الفوري بواسطة الإدارة");
            if (!provider.Verified)
            {
                provider.Verified = true;
                await _providerRepository.UpdateAsync(provider);
            }
        }

        // Server-side duplicate guard (prevents double creation from retries within 60 seconds)
        var recentCutoff = DateTime.UtcNow.AddSeconds(-60);
        var duplicateService = await _serviceRepository.GetAsync(s =>
            !s.IsDeleted &&
            s.Name == service.Name &&
            s.Phone1 == service.Phone1 &&
            s.CreatedAt >= recentCutoff);
        if (duplicateService != null)
        {
            return duplicateService.Id;
        }

        // Persist
        await _serviceRepository.AddAsync(service);

        if (request.CategoryLinks != null && request.CategoryLinks.Any())
        {
            foreach (var linkDto in request.CategoryLinks)
            {
                if (linkDto.MainCategoryId.HasValue || linkDto.CategoryId.HasValue || linkDto.SubCategoryId.HasValue)
                {
                    await _categoryLinkRepository.AddAsync(new ServiceCategoryLink(service.Id, linkDto.MainCategoryId, linkDto.CategoryId, linkDto.SubCategoryId));
                }
            }
        }

        // Save multiple images
        if (request.Images != null && request.Images.Any())
        {
            int order = 0;
            foreach (var imgUrl in request.Images.Distinct())
            {
                if (!string.IsNullOrWhiteSpace(imgUrl))
                {
                    await _imageRepository.AddAsync(new ServiceImage(service.Id, imgUrl, order, order == 0, isMenu: false));
                    order++;
                }
            }
        }

        // Save menu images
        if (request.MenuImages != null && request.MenuImages.Any())
        {
            int menuOrder = 0;
            foreach (var imgUrl in request.MenuImages.Distinct())
            {
                if (!string.IsNullOrWhiteSpace(imgUrl))
                {
                    await _imageRepository.AddAsync(new ServiceImage(service.Id, imgUrl, menuOrder, isMain: false, isMenu: true));
                    menuOrder++;
                }
            }
        }

        // 3. Trigger Notification & Marketing Scenario
        try
        {
            var ownerUserId = provider?.UserId ?? request.UserId;
            var primaryImage = request.Images?.FirstOrDefault();

            if (request.AutoApprove)
            {
                // A) Auto-Approved / Immediate Publish:
                // 1. Notify service owner: In-App + FCM Push
                if (!string.IsNullOrEmpty(ownerUserId))
                {
                    await _notificationService.SendNotificationAsync(
                        ownerUserId,
                        "تمت الموافقة على خدمتك ونشرها بنجاح 🎉",
                        $"تهانينا! تم اعتماد ونشر خدمتك «{formattedTitle}» على منصة خدماوي. يمكنك الآن مشاركة كارت التسويق ورسالتك الترويجية عبر واتساب لجلب العملاء.",
                        "ServiceApproved",
                        $"/service/{service.Id}",
                        primaryImage
                    );
                }

                // 2. Broadcast announcement to users (In-App + FCM)
                var broadcastDesc = !string.IsNullOrWhiteSpace(request.Description)
                    ? (request.Description.Length > 120 ? request.Description.Substring(0, 120) + "..." : request.Description)
                    : $"تمت إضافة خدمة جديدة «{formattedTitle}» على منصة خدماوي، تصفح تفاصيل الخدمة وتواصل مع مقدم الخدمة الآن!";

                await _notificationService.SendBroadcastAsync(
                    $"خدمة جديدة: {formattedTitle} ✨",
                    broadcastDesc,
                    "NewServiceAnnouncement",
                    $"/service/{service.Id}",
                    role: null,           // all users
                    governorateId: null,  // all governorates
                    cityId: request.CityId, // users in same city or surrounding
                    mainCategoryId: null,
                    imageUrl: primaryImage
                );
            }
            else
            {
                // B) Pending Approval:
                // 1. Notify service creator that request is under review
                if (!string.IsNullOrEmpty(ownerUserId))
                {
                    await _notificationService.SendNotificationAsync(
                        ownerUserId,
                        "تم استلام طلب إضافة خدمتك ⏳",
                        $"تم استلام طلب إضافة خدمتك «{formattedTitle}» بنجاح، وهي قيد المراجعة حالياً من قبل إدارة المنصة وسيتم إشعارك فور الاعتماد.",
                        "ServiceSubmitted",
                        "/provider/my-services",
                        primaryImage
                    );
                }

                // 2. Alert Admins to review and approve the service
                await _notificationService.SendBroadcastAsync(
                    "طلب اعتماد خدمة جديدة 📋",
                    $"تمت إضافة خدمة جديدة «{formattedTitle}» بواسطة ({provider?.BusinessName ?? "مقدم خدمة"}) وبانتظار المراجعة والاعتماد.",
                    "PendingServiceApproval",
                    "/admin/approvals",
                    role: "SuperAdmin",
                    governorateId: null,
                    cityId: null,
                    mainCategoryId: null,
                    imageUrl: primaryImage
                );
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[CreateServiceHandler] Notification dispatch error: {ex.Message}");
        }
        
        return service.Id;
    }

    private async Task<bool> IsClinicCategoryAsync(int? categoryId, int? subCategoryId)
    {
        try
        {
            if (categoryId.HasValue)
            {
                var category = await _categoryRepository.GetByIdAsync(categoryId.Value);
                if (category != null && category.Name.Trim().Contains("عيادات"))
                    return true;
            }

            if (subCategoryId.HasValue)
            {
                var subCat = await _subCategoryRepository.GetByIdAsync(subCategoryId.Value, includeProperties: "Category");
                if (subCat != null)
                {
                    if (subCat.Category != null && subCat.Category.Name.Trim().Contains("عيادات"))
                        return true;

                    if (subCat.CategoryId > 0)
                    {
                        var parentCat = await _categoryRepository.GetByIdAsync(subCat.CategoryId);
                        if (parentCat != null && parentCat.Name.Trim().Contains("عيادات"))
                            return true;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[CreateServiceHandler] IsClinicCategoryAsync check failed: {ex.Message}");
        }

        return false;
    }
}
