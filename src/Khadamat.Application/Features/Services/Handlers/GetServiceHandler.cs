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
        var rawSearch = request.Search?.Trim();
        var isSearching = !string.IsNullOrWhiteSpace(rawSearch);
        var isFilteringCategory = request.MainCategoryId.HasValue || request.CategoryId.HasValue || request.SubCategoryId.HasValue;

        // User requirement:
        // الخدمات الحكومية . اجعلها لا تظهر فى الخدمات المقترحة او القريبة او المميزة . هى لا تظهر الا اذا بحث عنها المستخدم
        bool excludeGovernment = request.ExcludeGovernment ?? (!isSearching && !isFilteringCategory);

        Expression<Func<Service, bool>>? searchPredicate = null;
        if (isSearching)
        {
            var search = rawSearch!.ToLower();
            var fullMatcher = BuildTermMatcher(search);

            var stopWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "في", "فى", "من", "عن", "على", "الى", "إلى", "مع", "ب", "أو", "او", "و", "يا", "لا", "هو", "هي", "داخل"
            };

            var tokens = search.Split(new[] { ' ', '\t', ',', '-', '+', '،' }, StringSplitOptions.RemoveEmptyEntries)
                               .Select(t => t.Trim())
                               .Where(t => t.Length > 1 && !stopWords.Contains(t))
                               .Distinct()
                               .Take(4)
                               .ToList();

            if (tokens.Count > 1)
            {
                Expression<Func<Service, bool>>? tokensAndExpr = null;
                foreach (var token in tokens)
                {
                    var tokenExpr = BuildTermMatcher(token);
                    tokensAndExpr = tokensAndExpr == null ? tokenExpr : tokensAndExpr.And(tokenExpr);
                }

                searchPredicate = tokensAndExpr != null ? fullMatcher.Or(tokensAndExpr) : fullMatcher;
            }
            else
            {
                searchPredicate = fullMatcher;
            }
        }

        Expression<Func<Service, bool>> baseFilter = s => 
            (!request.IsApproved.HasValue || s.Approved == request.IsApproved.Value) &&
            (!request.MainCategoryId.HasValue ||
                (s.Category != null && s.Category.MainCategoryId == request.MainCategoryId) ||
                (s.SubCategory != null && s.SubCategory.Category != null && s.SubCategory.Category.MainCategoryId == request.MainCategoryId) ||
                s.CategoryLinks.Any(cl => !cl.IsDeleted && cl.MainCategoryId == request.MainCategoryId)) &&
            (!request.CategoryId.HasValue || s.CategoryId == request.CategoryId || (s.SubCategory != null && s.SubCategory.CategoryId == request.CategoryId) || s.CategoryLinks.Any(cl => !cl.IsDeleted && cl.CategoryId == request.CategoryId)) &&
            (!request.SubCategoryId.HasValue || s.SubCategoryId == request.SubCategoryId || s.CategoryLinks.Any(cl => !cl.IsDeleted && cl.SubCategoryId == request.SubCategoryId)) &&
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

        Expression<Func<Service, bool>> filter = searchPredicate != null 
            ? baseFilter.And(searchPredicate) 
            : baseFilter;
        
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

    private static readonly Dictionary<string, string[]> SearchSynonyms = new(StringComparer.OrdinalIgnoreCase)
    {
        ["بلانكو"] = new[] { "blanco" },
        ["blanco"] = new[] { "بلانكو" },
        ["مارفل"] = new[] { "marvel" },
        ["مارڤل"] = new[] { "marvel" },
        ["marvel"] = new[] { "مارفل", "مارڤل" },
        ["سويت ارت"] = new[] { "sweet art" },
        ["sweet art"] = new[] { "سويت ارت" },
        ["سبيد"] = new[] { "speed" },
        ["speed"] = new[] { "سبيد" },
        ["زين"] = new[] { "zain" },
        ["zain"] = new[] { "زين" },
        ["تاكسيدو"] = new[] { "tuxedo" },
        ["tuxedo"] = new[] { "تاكسيدو" },
        ["ياسمينا"] = new[] { "yasmina" },
        ["yasmina"] = new[] { "ياسمينا" },
        ["اب براند"] = new[] { "up brand" },
        ["up brand"] = new[] { "اب براند" }
    };

    private static Expression<Func<Service, bool>> BuildTermMatcher(string term)
    {
        var expr = BuildSingleTermMatcher(term);
        var t = term.Trim().ToLower();
        var tNorm = t.Replace('أ', 'ا').Replace('إ', 'ا').Replace('آ', 'ا').Replace('ة', 'ه').Replace('ى', 'ي');

        if (SearchSynonyms.TryGetValue(t, out var syns) || SearchSynonyms.TryGetValue(tNorm, out syns))
        {
            foreach (var syn in syns)
            {
                expr = expr.Or(BuildSingleTermMatcher(syn));
            }
        }

        return expr;
    }

    private static Expression<Func<Service, bool>> BuildSingleTermMatcher(string term)
    {
        var t = term.Trim().ToLower();
        var tNorm1 = t.Replace('أ', 'ا').Replace('إ', 'ا').Replace('آ', 'ا').Replace('ة', 'ه').Replace('ى', 'ي');
        var tNorm2 = t.Replace('ا', 'أ').Replace('ه', 'ة').Replace('ي', 'ى');
        var tNoAl = t.StartsWith("ال") && t.Length > 3 ? t.Substring(2) : null;
        var tWithAl = !t.StartsWith("ال") && t.Length > 2 ? "ال" + t : null;

        return s =>
            s.Name.ToLower().Contains(t) ||
            s.Description.ToLower().Contains(t) ||
            (s.Specialization != null && s.Specialization.ToLower().Contains(t)) ||
            (s.Address != null && s.Address.ToLower().Contains(t)) ||
            (s.Notes != null && s.Notes.ToLower().Contains(t)) ||
            (s.Phone1 != null && s.Phone1.Contains(t)) ||
            (s.Phone2 != null && s.Phone2.Contains(t)) ||
            (s.WhatsApp != null && s.WhatsApp.Contains(t)) ||
            (s.City != null && (s.City.City_Name_AR.ToLower().Contains(t) || s.City.City_Name_EN.ToLower().Contains(t))) ||
            (s.City != null && s.City.Governorate != null && (s.City.Governorate.Governorate_Name_AR.ToLower().Contains(t) || s.City.Governorate.Governorate_Name_EN.ToLower().Contains(t))) ||
            (s.Category != null && s.Category.Name.ToLower().Contains(t)) ||
            (s.Category != null && s.Category.MainCategory != null && s.Category.MainCategory.Name.ToLower().Contains(t)) ||
            (s.SubCategory != null && s.SubCategory.Name.ToLower().Contains(t)) ||
            (s.SubCategory != null && s.SubCategory.Category != null && s.SubCategory.Category.Name.ToLower().Contains(t)) ||
            // Normalized variant 1
            s.Name.ToLower().Contains(tNorm1) ||
            s.Description.ToLower().Contains(tNorm1) ||
            (s.Specialization != null && s.Specialization.ToLower().Contains(tNorm1)) ||
            (s.Address != null && s.Address.ToLower().Contains(tNorm1)) ||
            (s.City != null && s.City.City_Name_AR.ToLower().Contains(tNorm1)) ||
            (s.City != null && s.City.Governorate != null && s.City.Governorate.Governorate_Name_AR.ToLower().Contains(tNorm1)) ||
            (s.Category != null && s.Category.Name.ToLower().Contains(tNorm1)) ||
            (s.SubCategory != null && s.SubCategory.Name.ToLower().Contains(tNorm1)) ||
            // Normalized variant 2
            s.Name.ToLower().Contains(tNorm2) ||
            (s.Specialization != null && s.Specialization.ToLower().Contains(tNorm2)) ||
            (s.City != null && s.City.City_Name_AR.ToLower().Contains(tNorm2)) ||
            (s.Category != null && s.Category.Name.ToLower().Contains(tNorm2)) ||
            // With or without "ال"
            (tNoAl != null && (s.Name.ToLower().Contains(tNoAl) || (s.City != null && s.City.City_Name_AR.ToLower().Contains(tNoAl)) || (s.City != null && s.City.Governorate != null && s.City.Governorate.Governorate_Name_AR.ToLower().Contains(tNoAl)))) ||
            (tWithAl != null && (s.Name.ToLower().Contains(tWithAl) || (s.City != null && s.City.City_Name_AR.ToLower().Contains(tWithAl)) || (s.City != null && s.City.Governorate != null && s.City.Governorate.Governorate_Name_AR.ToLower().Contains(tWithAl))));
    }
}

internal static class ExpressionHelper
{
    public static Expression<Func<T, bool>> And<T>(this Expression<Func<T, bool>> left, Expression<Func<T, bool>> right)
    {
        var param = Expression.Parameter(typeof(T), "x");
        var leftBody = new ReplaceVisitor(left.Parameters[0], param).Visit(left.Body);
        var rightBody = new ReplaceVisitor(right.Parameters[0], param).Visit(right.Body);
        return Expression.Lambda<Func<T, bool>>(Expression.AndAlso(leftBody!, rightBody!), param);
    }

    public static Expression<Func<T, bool>> Or<T>(this Expression<Func<T, bool>> left, Expression<Func<T, bool>> right)
    {
        var param = Expression.Parameter(typeof(T), "x");
        var leftBody = new ReplaceVisitor(left.Parameters[0], param).Visit(left.Body);
        var rightBody = new ReplaceVisitor(right.Parameters[0], param).Visit(right.Body);
        return Expression.Lambda<Func<T, bool>>(Expression.OrElse(leftBody!, rightBody!), param);
    }

    private sealed class ReplaceVisitor : ExpressionVisitor
    {
        private readonly Expression _from;
        private readonly Expression _to;
        public ReplaceVisitor(Expression from, Expression to) { _from = from; _to = to; }
        public override Expression? Visit(Expression? node) => node == _from ? _to : base.Visit(node);
    }
}
