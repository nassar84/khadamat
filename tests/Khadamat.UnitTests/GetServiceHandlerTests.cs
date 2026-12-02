using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AutoMapper;
using Khadamat.Application.Features.Services.Handlers;
using Khadamat.Application.Features.Services.Queries;
using Khadamat.Application.Interfaces;
using Khadamat.Application.Mapping;
using Khadamat.Domain.Entities;
using Khadamat.Infrastructure.Persistence;
using Khadamat.Infrastructure.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;

namespace Khadamat.UnitTests;

public class GetServiceHandlerTests
{
    private static KhadamatDbContext CreateDbContext(string dbName)
    {
        var options = new DbContextOptionsBuilder<KhadamatDbContext>()
            .UseInMemoryDatabase(databaseName: dbName)
            .Options;
        return new KhadamatDbContext(options);
    }

    private static GetServiceHandler CreateHandler(KhadamatDbContext db)
    {
        var serviceRepo = new GenericRepository<Service>(db);
        var providerRepo = new GenericRepository<ProviderProfile>(db);
        var userService = new Mock<IUserService>();
        userService
            .Setup(u => u.GetUsersBasicInfoAsync(It.IsAny<IEnumerable<string>>()))
            .ReturnsAsync(new Dictionary<string, (string Name, string Avatar)>());

        var mapper = new MapperConfiguration(cfg => cfg.AddProfile<MappingProfile>()).CreateMapper();
        return new GetServiceHandler(serviceRepo, providerRepo, userService.Object, mapper);
    }

    private static async Task SeedTestDataAsync(KhadamatDbContext db)
    {
        var mainFood = new MainCategory("مأكولات ومشروبات", "fa-utensils", "#f97316", 1);
        var mainMaint = new MainCategory("صيانة", "fa-wrench", "#2563eb", 2);
        var mainEdu = new MainCategory("تعليم", "fa-graduation-cap", "#16a34a", 3);
        var mainGov = new MainCategory("خدمات حكومية", "fa-landmark", "gov", 4);
        db.MainCategories.AddRange(mainFood, mainMaint, mainEdu, mainGov);
        await db.SaveChangesAsync();

        var catHomeFood = new Category("اكل بيتى", mainFood.Id);
        var catPlumbing = new Category("سباكة", mainMaint.Id);
        var catScience = new Category("دروس علوم", mainEdu.Id);
        var catCivilRegistry = new Category("السجل المدني", mainGov.Id);
        db.Categories.AddRange(catHomeFood, catPlumbing, catScience, catCivilRegistry);
        await db.SaveChangesAsync();

        var subPipes = new SubCategory("تأسيس سباكة", catPlumbing.Id);
        db.SubCategories.Add(subPipes);
        await db.SaveChangesAsync();

        var gov1 = new Governorate { Governorate_Name_AR = "القاهرة", Governorate_Name_EN = "Cairo", Approved = true };
        var gov2 = new Governorate { Governorate_Name_AR = "شمال سيناء", Governorate_Name_EN = "North Sinai", Approved = true };
        db.Governorates.AddRange(gov1, gov2);
        await db.SaveChangesAsync();

        var cityCairo = new City { GovernorateId = gov1.Id, City_Name_AR = "مدينة نصر", City_Name_EN = "Nasr City", Approved = true };
        var cityArish = new City { GovernorateId = gov2.Id, City_Name_AR = "العريش", City_Name_EN = "Arish", Approved = true };
        db.Cities.AddRange(cityCairo, cityArish);
        await db.SaveChangesAsync();

        var foodService = new Service(null, catHomeFood.Id, cityArish.Id, "دايما عامر للأكل البيتي", "خضروات طازجة وتفريزات", "العريش", 1);
        foodService.SetSpecialization("أكل بيتي وخضروات طازجة وتفريزات");
        foodService.Approve();

        var plumbingSubService = new Service(subPipes.Id, null, cityCairo.Id, "السباك المحترف", "صيانة مواسير", "مدينة نصر", 1);
        plumbingSubService.Approve();

        var eduService = new Service(null, catScience.Id, cityCairo.Id, "أستاذ أحمد علوم", "دروس تأسيس", "مدينة نصر", 1);
        eduService.SetSpecialization("علوم - ابتدائي");
        eduService.Approve();

        var govService = new Service(null, catCivilRegistry.Id, cityCairo.Id, "مكتب السجل المدني", "استخراج بطاقة", "مدينة نصر", 1);
        govService.Approve();

        var unapprovedService = new Service(null, catPlumbing.Id, cityCairo.Id, "خدمة قيد المراجعة", "وصف", "مدينة نصر", 1);

        db.Services.AddRange(foodService, plumbingSubService, eduService, govService, unapprovedService);

        // Add extra approved maintenance services so total non-gov > 10 (tests PageSize > 10 "All" listing)
        for (int i = 1; i <= 10; i++)
        {
            var extra = new Service(null, catPlumbing.Id, cityCairo.Id, $"فني سباكة رقم {i}", "خدمة صيانة منزلية", "مدينة نصر", 1);
            extra.Approve();
            db.Services.Add(extra);
        }

        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Handle_MainCategoryIdFilter_MatchesCategoryAndSubCategoryServices()
    {
        await using var db = CreateDbContext(nameof(Handle_MainCategoryIdFilter_MatchesCategoryAndSubCategoryServices));
        await SeedTestDataAsync(db);
        var handler = CreateHandler(db);

        var maintMainId = await db.MainCategories.Where(m => m.Name == "صيانة").Select(m => m.Id).FirstAsync();
        var result = await handler.Handle(new GetServiceQuery
        {
            MainCategoryId = maintMainId,
            IsApproved = true,
            Page = 1,
            PageSize = 50
        }, CancellationToken.None);

        Assert.Equal(11, result.TotalCount);
        Assert.Equal(11, result.Items.Count);
        Assert.Contains(result.Items, s => s.Title == "السباك المحترف");
    }

    [Fact]
    public async Task Handle_MainCategoryIdGovernment_IncludesGovernmentServices()
    {
        await using var db = CreateDbContext(nameof(Handle_MainCategoryIdGovernment_IncludesGovernmentServices));
        await SeedTestDataAsync(db);
        var handler = CreateHandler(db);

        var govMainId = await db.MainCategories.Where(m => m.Name == "خدمات حكومية").Select(m => m.Id).FirstAsync();
        var result = await handler.Handle(new GetServiceQuery
        {
            MainCategoryId = govMainId,
            IsApproved = true,
            Page = 1,
            PageSize = 50
        }, CancellationToken.None);

        Assert.Single(result.Items);
        Assert.Equal("مكتب السجل المدني", result.Items[0].Title);
    }

    [Fact]
    public async Task Handle_GeneralAllQuery_ExcludesGovernmentAndReturnsFullPageUpTo50()
    {
        await using var db = CreateDbContext(nameof(Handle_GeneralAllQuery_ExcludesGovernmentAndReturnsFullPageUpTo50));
        await SeedTestDataAsync(db);
        var handler = CreateHandler(db);

        var result = await handler.Handle(new GetServiceQuery
        {
            IsApproved = true,
            Page = 1,
            PageSize = 50
        }, CancellationToken.None);

        Assert.Equal(13, result.TotalCount);
        Assert.Equal(13, result.Items.Count);
        Assert.DoesNotContain(result.Items, s => s.Title == "مكتب السجل المدني");
        Assert.DoesNotContain(result.Items, s => s.Title == "خدمة قيد المراجعة");
    }

    [Fact]
    public async Task Handle_SearchArabicVariant_MatchesNormalizedCategoryAndServiceName()
    {
        await using var db = CreateDbContext(nameof(Handle_SearchArabicVariant_MatchesNormalizedCategoryAndServiceName));
        await SeedTestDataAsync(db);
        var handler = CreateHandler(db);

        var foodSearch = await handler.Handle(new GetServiceQuery
        {
            Search = "اكل بيتي",
            IsApproved = true,
            Page = 1,
            PageSize = 50
        }, CancellationToken.None);

        Assert.Contains(foodSearch.Items, s => s.Title == "دايما عامر للأكل البيتي");

        var govSearch = await handler.Handle(new GetServiceQuery
        {
            Search = "السجل",
            IsApproved = true,
            Page = 1,
            PageSize = 50
        }, CancellationToken.None);

        Assert.Contains(govSearch.Items, s => s.Title == "مكتب السجل المدني");
    }

    [Fact]
    public async Task Handle_GovernorateAndCityFilters_ReturnOnlyMatchingLocationServices()
    {
        await using var db = CreateDbContext(nameof(Handle_GovernorateAndCityFilters_ReturnOnlyMatchingLocationServices));
        await SeedTestDataAsync(db);
        var handler = CreateHandler(db);

        var arishCityId = await db.Cities.Where(c => c.City_Name_AR == "العريش").Select(c => c.Id).FirstAsync();
        var arishResult = await handler.Handle(new GetServiceQuery
        {
            CityId = arishCityId,
            IsApproved = true,
            Page = 1,
            PageSize = 50
        }, CancellationToken.None);

        Assert.Single(arishResult.Items);
        Assert.Equal("دايما عامر للأكل البيتي", arishResult.Items[0].Title);

        var cairoGovId = await db.Governorates.Where(g => g.Governorate_Name_AR == "القاهرة").Select(g => g.Id).FirstAsync();
        var cairoResult = await handler.Handle(new GetServiceQuery
        {
            GovernorateId = cairoGovId,
            IsApproved = true,
            Page = 1,
            PageSize = 50
        }, CancellationToken.None);

        Assert.Equal(12, cairoResult.TotalCount);
        Assert.DoesNotContain(cairoResult.Items, s => s.Title == "دايما عامر للأكل البيتي");
    }
}
