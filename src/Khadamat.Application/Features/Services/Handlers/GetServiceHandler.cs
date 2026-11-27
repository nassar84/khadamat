using MediatR;
using System.Threading;
using System.Threading.Tasks;
using Khadamat.Domain.Entities;
using Khadamat.Application.Interfaces;
using Khadamat.Application.Common.Models;
using Khadamat.Application.DTOs;
using AutoMapper;
using System.Linq.Expressions;
using System;
using System.Linq;

namespace Khadamat.Application.Features.Services.Handlers;

public class GetServiceHandler : IRequestHandler<Queries.GetServiceQuery, PaginatedResult<ServiceDto>>
{
    private readonly IGenericRepository<Service> _repository;
    private readonly IGenericRepository<ProviderProfile> _providerRepo;
    private readonly IUserService _userService;
    private readonly IMapper _mapper;

    public GetServiceHandler(
        IGenericRepository<Service> repository, 
        IGenericRepository<ProviderProfile> providerRepo,
        IUserService userService,
        IMapper mapper)
    {
        _repository = repository;
        _providerRepo = providerRepo;
        _userService = userService;
        _mapper = mapper;
    }

    public async Task<PaginatedResult<ServiceDto>> Handle(Queries.GetServiceQuery request, CancellationToken cancellationToken)
    {
        var page = request.Page > 0 ? request.Page : 1;
        var pageSize = request.PageSize > 0 ? request.PageSize : 10;
        var search = request.Search?.Trim().ToLower();
        var isSearching = !string.IsNullOrWhiteSpace(search);
        var isFilteringCategory = request.CategoryId.HasValue || request.SubCategoryId.HasValue;

        // تطبيع البحث باللغة العربية (همزات، تاء مربوطة، ياء وألف مقصورة)
        string? searchVariant1 = null;
        string? searchVariant2 = null;
        if (isSearching)
        {
            searchVariant1 = search!
                .Replace('أ', 'ا').Replace('إ', 'ا').Replace('آ', 'ا')
                .Replace('ة', 'ه').Replace('ى', 'ي');
            searchVariant2 = search!
                .Replace('ا', 'أ')
                .Replace('ه', 'ة').Replace('ي', 'ى');
            if (searchVariant1 == search) searchVariant1 = null;
            if (searchVariant2 == search) searchVariant2 = null;
        }

        // User requirement:
        // الخدمات الحكومية . اجعلها لا تظهر فى الخدمات المقترحة او القريبة او المميزة . هى لا تظهر الا اذا بحث عنها المستخدم
        bool excludeGovernment = request.ExcludeGovernment ?? (!isSearching && !isFilteringCategory);

        Expression<Func<Service, bool>> filter = s => 
            (!request.IsApproved.HasValue || s.Approved == request.IsApproved.Value) &&
            (string.IsNullOrEmpty(search) || 
             s.Name.ToLower().Contains(search) || 
             s.Description.ToLower().Contains(search) || 
             (s.Specialization != null && s.Specialization.ToLower().Contains(search)) ||
             (searchVariant1 != null && (s.Name.ToLower().Contains(searchVariant1) || s.Description.ToLower().Contains(searchVariant1) || (s.Specialization != null && s.Specialization.ToLower().Contains(searchVariant1)))) ||
             (searchVariant2 != null && (s.Name.ToLower().Contains(searchVariant2) || s.Description.ToLower().Contains(searchVariant2) || (s.Specialization != null && s.Specialization.ToLower().Contains(searchVariant2))))
            ) &&
            // Fix: If categoryId is provided, also check services through their sub-categories
            (!request.CategoryId.HasValue || s.CategoryId == request.CategoryId || (s.SubCategory != null && s.SubCategory.CategoryId == request.CategoryId)) &&
            (!request.SubCategoryId.HasValue || s.SubCategoryId == request.SubCategoryId) &&
            (!request.CityId.HasValue || s.CityId == request.CityId) &&
            (!request.GovernorateId.HasValue || (s.City != null && s.City.GovernorateId == request.GovernorateId)) &&
            (string.IsNullOrEmpty(request.Specialization) || (s.Specialization != null && s.Specialization.Contains(request.Specialization))) &&
            (string.IsNullOrEmpty(request.Location) || (s.Address != null && s.Address.Contains(request.Location))) &&
            (!excludeGovernment || !(
                (s.Category != null && s.Category.MainCategory != null && (s.Category.MainCategory.Name.Contains("حكوم") || s.Category.MainCategory.Color == "gov")) ||
                (s.SubCategory != null && s.SubCategory.Category != null && s.SubCategory.Category.MainCategory != null && (s.SubCategory.Category.MainCategory.Name.Contains("حكوم") || s.SubCategory.Category.MainCategory.Color == "gov")) ||
                (s.Category != null && s.Category.Name.Contains("حكوم")) ||
                (s.SubCategory != null && s.SubCategory.Name.Contains("حكوم"))
            ));
        
        // Includes for mapping
        string includes = "Category,Category.MainCategory,SubCategory,SubCategory.Category,SubCategory.Category.MainCategory,City,City.Governorate,Ratings,Likes";

        Func<IQueryable<Service>, IOrderedQueryable<Service>> orderBy = request.SortBy switch
        {
            "price-asc"      => q => q.OrderBy(s => s.Price ?? decimal.MaxValue),
            "price-desc"     => q => q.OrderByDescending(s => s.Price ?? 0),
            "rating"         => q => q.OrderByDescending(s => s.Ratings.Any() ? s.Ratings.Average(r => (double?)r.Stars) : 0)
                                      .ThenByDescending(s => s.CreatedAt),
            "latest"         => q => q.OrderByDescending(s => s.CreatedAt),
            "display-order"  => q => q.OrderBy(s => s.DisplayOrder).ThenByDescending(s => s.CreatedAt),
            // Default: DisplayOrder first (admin-controlled priority), then by rating
            _                => q => q.OrderBy(s => s.DisplayOrder == 0 ? int.MaxValue : s.DisplayOrder)
                                      .ThenByDescending(s => s.Ratings.Any() ? s.Ratings.Average(r => (double?)r.Stars) : 0)
                                      .ThenByDescending(s => s.CreatedAt)
        };

        var pagedItems = await _repository.GetPagedAsync(page, pageSize, filter, 
            orderBy: orderBy, 
            includeProperties: includes);
            
        var totalCount = await _repository.CountAsync(filter);
        
        var dtos = _mapper.Map<List<ServiceDto>>(pagedItems);
        
        // Fetch Provider Details for all services in the page
        var providerProfileIds = pagedItems.Select(s => s.ProviderProfileId).Distinct().ToList();
        var providers = providerProfileIds.Any()
            ? await _providerRepo.GetPagedAsync(1, providerProfileIds.Count, p => providerProfileIds.Contains(p.Id))
            : new List<ProviderProfile>();
        var providersDict = providers.ToDictionary(p => p.Id, p => p);
        
        var userIds = providers.Where(p => !string.IsNullOrEmpty(p.UserId)).Select(p => p.UserId).Distinct().ToList();
        var userDict = userIds.Any()
            ? await _userService.GetUsersBasicInfoAsync(userIds)
            : new Dictionary<string, (string Name, string Avatar)>();
        
        // Map City, Governorate, Provider, and Category hierarchy information for each service
        foreach (var dto in dtos)
        {
            var service = pagedItems.FirstOrDefault(s => s.Id == dto.Id);
            if (service != null)
            {
                dto.LikesCount = service.Likes?.Count ?? 0;
                if (service.Ratings != null && service.Ratings.Any())
                {
                    dto.Rating = Math.Round(service.Ratings.Average(r => r.Stars), 1);
                    dto.RatersCount = service.Ratings.Count;
                }

                if (service.City != null)
                {
                    dto.CityName = service.City.City_Name_AR;
                    dto.CityNameEn = service.City.City_Name_EN;
                    dto.GovernorateId = service.City.GovernorateId;
                    
                    if (service.City.Governorate != null)
                    {
                        dto.GovernorateName = service.City.Governorate.Governorate_Name_AR;
                        dto.GovernorateNameEn = service.City.Governorate.Governorate_Name_EN;
                    }
                }

                // Explicitly map Category & SubCategory hierarchy and image URLs
                if (service.SubCategory != null)
                {
                    dto.SubCategoryId = service.SubCategoryId;
                    dto.SubCategoryName = service.SubCategory.Name;
                    dto.SubCategoryImageUrl = service.SubCategory.ImageUrl;

                    if (service.SubCategory.Category != null)
                    {
                        dto.CategoryId = service.SubCategory.CategoryId;
                        dto.CategoryName = service.SubCategory.Category.Name;
                        dto.CategoryImageUrl = service.SubCategory.Category.ImageUrl;

                        if (service.SubCategory.Category.MainCategory != null)
                        {
                            dto.MainCategoryId = service.SubCategory.Category.MainCategoryId;
                            dto.MainCategoryName = service.SubCategory.Category.MainCategory.Name;
                            dto.MainCategoryImageUrl = service.SubCategory.Category.MainCategory.ImageUrl;
                        }
                    }
                }
                else if (service.Category != null)
                {
                    dto.CategoryId = service.CategoryId;
                    dto.CategoryName = service.Category.Name;
                    dto.CategoryImageUrl = service.Category.ImageUrl;

                    if (service.Category.MainCategory != null)
                    {
                        dto.MainCategoryId = service.Category.MainCategoryId;
                        dto.MainCategoryName = service.Category.MainCategory.Name;
                        dto.MainCategoryImageUrl = service.Category.MainCategory.ImageUrl;
                    }
                }
            }

            if (service != null && providersDict.TryGetValue(service.ProviderProfileId, out var provider))
            {
                dto.UserId = provider.UserId ?? service.UserCreated;
                string actualUserName = "مقدم خدمة";
                if (!string.IsNullOrEmpty(provider.UserId) && userDict.TryGetValue(provider.UserId, out var userInfo) && !string.IsNullOrWhiteSpace(userInfo.Name))
                {
                    actualUserName = userInfo.Name;
                }
                
                dto.ProviderName = !string.IsNullOrWhiteSpace(provider.BusinessName)
                    ? provider.BusinessName
                    : actualUserName;
                dto.ProviderPhoto = provider.Photo;
                dto.IsProviderVerified = provider.Verified;
            }
        }
        
        return new PaginatedResult<ServiceDto>(dtos, totalCount, page, pageSize);
    }
}
