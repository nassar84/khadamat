using MediatR;
using AutoMapper;
using Khadamat.Application.DTOs;
using Khadamat.Application.Features.Services.Queries;
using Khadamat.Application.Interfaces;
using Khadamat.Domain.Entities;
using System.Linq;

namespace Khadamat.Application.Features.Services.Handlers;

public class GetServiceByIdHandler : IRequestHandler<GetServiceByIdQuery, ServiceDto?>
{
    private readonly IGenericRepository<Service> _serviceRepo;
    private readonly IGenericRepository<ProviderProfile> _providerRepo;
    private readonly IGenericRepository<Post> _postRepo;
    private readonly IMapper _mapper;
    private readonly IUserService _userService;

    public GetServiceByIdHandler(
        IGenericRepository<Service> serviceRepo,
        IGenericRepository<ProviderProfile> providerRepo,
        IGenericRepository<Post> postRepo,
        IMapper mapper,
        IUserService userService)
    {
        _serviceRepo = serviceRepo;
        _providerRepo = providerRepo;
        _postRepo = postRepo;
        _mapper = mapper;
        _userService = userService;
    }

    public async Task<ServiceDto?> Handle(GetServiceByIdQuery request, CancellationToken cancellationToken)
    {
        string includes = "Category,Category.MainCategory,SubCategory,Ratings,Likes,SubCategory.Category,SubCategory.Category.MainCategory,City,City.Governorate,Images";
        
        var services = await _serviceRepo.GetPagedAsync(1, 1, 
            filter: s => s.Id == request.Id, 
            includeProperties: includes);
            
        var service = services.FirstOrDefault();

        if (service == null) return null;

        // Increment ViewsCount
        service.IncrementViews();
        await _serviceRepo.UpdateAsync(service);

        var dto = _mapper.Map<ServiceDto>(service);
        dto.LikesCount = service.Likes?.Count ?? 0;
        
        // Map City and Governorate information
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

        // Explicitly map hierarchy
        if (service.SubCategory != null)
        {
            dto.SubCategoryId = service.SubCategoryId;
            dto.SubCategoryName = service.SubCategory.Name;

            if (service.SubCategory.Category != null)
            {
                dto.CategoryId = service.SubCategory.CategoryId;
                dto.CategoryName = service.SubCategory.Category.Name;

                if (service.SubCategory.Category.MainCategory != null)
                {
                    dto.MainCategoryId = service.SubCategory.Category.MainCategoryId;
                    dto.MainCategoryName = service.SubCategory.Category.MainCategory.Name;
                }
            }
        }
        else if (service.Category != null)
        {
            dto.CategoryId = service.CategoryId;
            dto.CategoryName = service.Category.Name;

            if (service.Category.MainCategory != null)
            {
                dto.MainCategoryId = service.Category.MainCategoryId;
                dto.MainCategoryName = service.Category.MainCategory.Name;
            }
        }

        // Fetch Provider Name & Photo & Subscription
        var providers = await _providerRepo.GetPagedAsync(1, 1, 
            filter: p => p.Id == service.ProviderProfileId, 
            includeProperties: "Subscription");
        var provider = providers.FirstOrDefault();

        if (provider == null && !string.IsNullOrEmpty(service.UserCreated))
        {
            var userProviders = await _providerRepo.GetPagedAsync(1, 1,
                filter: p => p.UserId == service.UserCreated,
                includeProperties: "Subscription");
            provider = userProviders.FirstOrDefault();
        }

        dto.UserId = provider?.UserId ?? service.UserCreated;

        // Government services are permanently active and do not require subscriptions
        bool isGovernment = (service.Category?.MainCategoryId == 10)
            || (service.Category?.MainCategory != null && (service.Category.MainCategory.Name.Contains("حكوم") || service.Category.MainCategory.Color == "gov"))
            || (service.SubCategory?.Category != null && (service.SubCategory.Category.MainCategoryId == 10 || (service.SubCategory.Category.MainCategory?.Name.Contains("حكوم") ?? false) || service.SubCategory.Category.MainCategory?.Color == "gov"))
            || (service.Category != null && service.Category.Name.Contains("حكوم"))
            || (service.SubCategory != null && service.SubCategory.Name.Contains("حكوم"))
            || (provider != null && ((provider.BusinessName != null && provider.BusinessName.Contains("حكوم")) || provider.Id == 17));

        if (isGovernment)
        {
            dto.IsProviderSubscriptionActive = true;
            dto.ProviderSubscriptionMessage = null;
        }
        else if (provider != null)
        {
            // Check Subscription Active State (if null, fallback to active to avoid false expired lockouts)
            bool isSubActive = provider.Subscription == null 
                || (provider.Subscription.IsActive && provider.Subscription.EndDate >= DateTime.UtcNow);

            dto.IsProviderSubscriptionActive = isSubActive;
            if (!isSubActive)
            {
                dto.ProviderSubscriptionMessage = "هذه الخدمة غير متاحة حالياً لانتهاء فترة اشتراك مقدم الخدمة.";
            }
        }

        if (provider != null)
        {
            dto.IsProviderVerified = provider.Verified;

            string actualUserName = "مقدم خدمة";
            if (!string.IsNullOrEmpty(provider.UserId))
            {
                var pUserDict = await _userService.GetUsersBasicInfoAsync(new List<string> { provider.UserId });
                if (pUserDict.TryGetValue(provider.UserId, out var pUserInfo) && !string.IsNullOrWhiteSpace(pUserInfo.Name))
                {
                    actualUserName = pUserInfo.Name;
                }
            }

            dto.ProviderName = !string.IsNullOrWhiteSpace(provider.BusinessName) 
                ? provider.BusinessName 
                : actualUserName;
                
            dto.ProviderPhoto = provider.Photo;
            
            // Fetch Posts — wrapped in try/catch in case the ServiceId column
            // hasn't been migrated yet in the database.
            try
            {
                var posts = await _postRepo.GetPagedAsync(1, 5,
                    filter: p => p.ServiceId == service.Id,
                    orderBy: q => q.OrderByDescending(x => x.CreatedAt),
                    includeProperties: "Likes,Comments");

                var commentUserIds = posts
                    .SelectMany(p => p.Comments ?? Enumerable.Empty<Comment>())
                    .Where(c => !string.IsNullOrEmpty(c.UserId))
                    .Select(c => c.UserId).Distinct().ToList();
                var commentUserDict = commentUserIds.Any()
                    ? await _userService.GetUsersBasicInfoAsync(commentUserIds)
                    : new Dictionary<string, (string Name, string Avatar)>();

                dto.Posts = posts.Select(p => new PostDto
                {
                    Id = p.Id,
                    Content = p.Content,
                    ImageUrl = p.ImageUrl,
                    CreatedAt = p.CreatedAt,
                    LikesCount = p.Likes?.Count ?? 0,
                    CommentsCount = p.Comments?.Count ?? 0,
                    Comments = (p.Comments ?? Enumerable.Empty<Comment>()).Select(c =>
                    {
                        commentUserDict.TryGetValue(c.UserId, out var cUser);
                        return new CommentDto
                        {
                            Id = c.Id,
                            Text = c.Text,
                            CreatedAt = c.CreatedAt,
                            UserName = !string.IsNullOrEmpty(cUser.Name) ? cUser.Name : "مستخدم"
                        };
                    }).OrderByDescending(c => c.CreatedAt).ToList()
                }).ToList();
            }
            catch (Exception ex)
            {
                // Posts column may not exist in the DB yet — return empty list gracefully
                Console.WriteLine($"[GetServiceByIdHandler] Posts fetch skipped: {ex.Message}");
                dto.Posts = new List<PostDto>();
            }
        }

        // Map Ratings to Reviews manually if Mapper didn't do it (Mapper handles basic mapping but customization here is fine)
        if (service.Ratings != null && service.Ratings.Any())
        {
            var userIds = service.Ratings.Where(r => !string.IsNullOrEmpty(r.UserId)).Select(r => r.UserId).Distinct().ToList();
            var userDict = userIds.Any()
                ? await _userService.GetUsersBasicInfoAsync(userIds)
                : new Dictionary<string, (string Name, string Avatar)>();

            dto.Reviews = service.Ratings.Select(r => {
                var userInfo = (!string.IsNullOrEmpty(r.UserId) && userDict.TryGetValue(r.UserId, out var info)) ? info : default;
                return new ReviewDto
                {
                    Id = r.Id,
                    UserId = r.UserId,
                    Rating = r.Stars,
                    Comment = r.Comment,
                    CreatedAt = r.Date,
                    UserName = !string.IsNullOrWhiteSpace(userInfo.Name) ? userInfo.Name : "مستخدم",
                    UserAvatar = !string.IsNullOrWhiteSpace(userInfo.Avatar) ? userInfo.Avatar : null
                };
            }).OrderByDescending(r => r.CreatedAt).ToList();
            
            dto.Rating = Math.Round(service.Ratings.Average(r => r.Stars), 1);
            dto.RatersCount = service.Ratings.Count;
        }

        return dto;
    }
}
