using MediatR;
using System.Threading;
using System.Threading.Tasks;
using Khadamat.Domain.Entities;
using Khadamat.Application.Interfaces;
using Khadamat.Application.Common.Helpers;
using System;
using System.Linq;

namespace Khadamat.Application.Features.Services.Handlers;

public class UpdateServiceHandler : IRequestHandler<Commands.UpdateServiceCommand, bool>
{
    private readonly IGenericRepository<Service> _serviceRepository;
    private readonly IGenericRepository<ProviderProfile> _providerRepository;
    private readonly IGenericRepository<Category> _categoryRepository;
    private readonly IGenericRepository<SubCategory> _subCategoryRepository;
    private readonly IGenericRepository<ServiceImage> _imageRepository;
    private readonly IGenericRepository<ServiceCategoryLink> _categoryLinkRepository;
    private readonly IServiceCardService _serviceCardService;

    public UpdateServiceHandler(
        IGenericRepository<Service> serviceRepository,
        IGenericRepository<ProviderProfile> providerRepository,
        IGenericRepository<Category> categoryRepository,
        IGenericRepository<SubCategory> subCategoryRepository,
        IGenericRepository<ServiceImage> imageRepository,
        IGenericRepository<ServiceCategoryLink> categoryLinkRepository,
        IServiceCardService serviceCardService)
    {
        _serviceRepository = serviceRepository;
        _providerRepository = providerRepository;
        _categoryRepository = categoryRepository;
        _subCategoryRepository = subCategoryRepository;
        _imageRepository = imageRepository;
        _categoryLinkRepository = categoryLinkRepository;
        _serviceCardService = serviceCardService;
    }

    public async Task<bool> Handle(Commands.UpdateServiceCommand request, CancellationToken cancellationToken)
    {
        var service = await _serviceRepository.GetByIdAsync(request.Id);
        
        if (service == null)
        {
            return false;
        }

        // Verify ownership (allow Admins or the owner provider/creator)
        if (!request.IsAdmin)
        {
            var provider = await _providerRepository.GetAsync(p => p.UserId == request.UserId);
            var isOwner = (provider != null && service.ProviderProfileId == provider.Id)
                          || (!string.IsNullOrEmpty(service.UserCreated) && service.UserCreated == request.UserId);
            if (!isOwner)
            {
                throw new UnauthorizedAccessException("You do not have permission to edit this service.");
            }
        }

        int? catId = request.CategoryId ?? service.CategoryId;
        int? subCatId = request.SubCategoryId ?? service.SubCategoryId;
        bool isClinic = await IsClinicCategoryAsync(catId, subCatId);
        string formattedTitle = ClinicServiceHelper.FormatDoctorNameIfNeeded(request.Title, isClinic);

        // Update basic details using Domain methods
        service.UpdateDetails(
            formattedTitle,
            request.Description,
            request.Address ?? string.Empty,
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

        // Update hierarchy using Domain methods
        service.SetCategory(request.CategoryId, request.SubCategoryId);
        service.SetFacebookVideoUrl(request.FacebookVideoUrl);

        if (request.CategoryLinks != null)
        {
            var existingLinks = await _categoryLinkRepository.GetPagedAsync(1, 100, filter: cl => cl.ServiceId == service.Id);
            foreach (var link in existingLinks)
            {
                await _categoryLinkRepository.DeleteAsync(link);
            }
            foreach (var linkDto in request.CategoryLinks)
            {
                if (linkDto.MainCategoryId.HasValue || linkDto.CategoryId.HasValue || linkDto.SubCategoryId.HasValue)
                {
                    await _categoryLinkRepository.AddAsync(new ServiceCategoryLink(service.Id, linkDto.MainCategoryId, linkDto.CategoryId, linkDto.SubCategoryId));
                }
            }
        }
        
        // Update location
        service.UpdateLocation(request.CityId);
        
        // Update images
        if (request.Images != null || request.MenuImages != null)
        {
            if (request.Images != null && request.Images.Any())
            {
                var mainImg = CleanImageName(request.Images.First());
                service.SetImage(mainImg);
            }
            else if (request.Images != null && !request.Images.Any())
            {
                service.SetImage(null);
            }

            // Sync ServiceImage collection
            try
            {
                var existingImages = await _imageRepository.GetPagedAsync(1, 100, filter: img => img.ServiceId == service.Id);
                foreach (var img in existingImages)
                {
                    await _imageRepository.DeleteAsync(img);
                }

                if (request.Images != null)
                {
                    int order = 0;
                    foreach (var imgUrl in request.Images.Distinct())
                    {
                        if (!string.IsNullOrWhiteSpace(imgUrl))
                        {
                            var cleanUrl = CleanImageName(imgUrl);
                            await _imageRepository.AddAsync(new ServiceImage(service.Id, cleanUrl, order, order == 0, isMenu: false));
                            order++;
                        }
                    }
                }

                if (request.MenuImages != null)
                {
                    int menuOrder = 0;
                    foreach (var imgUrl in request.MenuImages.Distinct())
                    {
                        if (!string.IsNullOrWhiteSpace(imgUrl))
                        {
                            var cleanUrl = CleanImageName(imgUrl);
                            await _imageRepository.AddAsync(new ServiceImage(service.Id, cleanUrl, menuOrder, isMain: false, isMenu: true));
                            menuOrder++;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[UpdateServiceHandler] Error syncing service images: {ex.Message}");
            }
        }

        await _serviceRepository.UpdateAsync(service);

        // Regenerate and invalidate stale share cards so social posts always reflect new data & images
        try
        {
            await _serviceCardService.GenerateCardAsync(service.Id, force: true, cancellationToken);
        }
        catch (Exception exCard)
        {
            Console.WriteLine($"[UpdateServiceHandler] Warning regenerating card: {exCard.Message}");
        }
        
        return true;
    }

    private static string CleanImageName(string pathOrUrl)
    {
        if (string.IsNullOrWhiteSpace(pathOrUrl)) return pathOrUrl;
        if (pathOrUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase) || 
            pathOrUrl.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            return pathOrUrl;
        return System.IO.Path.GetFileName(pathOrUrl);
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
            Console.WriteLine($"[UpdateServiceHandler] IsClinicCategoryAsync check failed: {ex.Message}");
        }

        return false;
    }
}
