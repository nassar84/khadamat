using System.Collections.Generic;
using System.Linq;
using AutoMapper;
using Khadamat.Application.DTOs;
using Khadamat.Application.Features.Services.Commands;
using Khadamat.Application.Mapping;
using Khadamat.Domain.Entities;
using Xunit;

namespace Khadamat.UnitTests;

public class ServiceMenuImagesTests
{
    private readonly IMapper _mapper;

    public ServiceMenuImagesTests()
    {
        var config = new MapperConfiguration(cfg =>
        {
            cfg.AddProfile<MappingProfile>();
        });
        _mapper = config.CreateMapper();
    }

    [Fact]
    public void ServiceImage_SetsIsMenu_Correctly()
    {
        var regularImg = new ServiceImage(1, "dish.jpg", 0, isMain: true, isMenu: false);
        var menuImg = new ServiceImage(1, "menu_p1.jpg", 1, isMain: false, isMenu: true);

        Assert.False(regularImg.IsMenu);
        Assert.True(regularImg.IsMain);

        Assert.True(menuImg.IsMenu);
        Assert.False(menuImg.IsMain);

        menuImg.SetAsMenu(false);
        Assert.False(menuImg.IsMenu);

        menuImg.SetAsMenu(true);
        Assert.True(menuImg.IsMenu);
    }

    [Fact]
    public void MappingProfile_SeparatesImagesAndMenuImages_Correctly()
    {
        var service = new Service(
            subCategoryId: null,
            categoryId: 4,
            cityId: 1,
            name: "مطعم المشويات الأصيل",
            description: "أشهى المأكولات والمشروبات",
            address: "شارع النيل",
            providerProfileId: 10
        );

        var img1 = new ServiceImage(service.Id, "facade.jpg", 0, isMain: true, isMenu: false);
        var img2 = new ServiceImage(service.Id, "interior.jpg", 1, isMain: false, isMenu: false);
        var menu1 = new ServiceImage(service.Id, "menu_p1.jpg", 0, isMain: false, isMenu: true);
        var menu2 = new ServiceImage(service.Id, "menu_p2.jpg", 1, isMain: false, isMenu: true);

        service.Images.Add(img1);
        service.Images.Add(img2);
        service.Images.Add(menu1);
        service.Images.Add(menu2);

        var dto = _mapper.Map<ServiceDto>(service);

        Assert.Equal(2, dto.Images.Count);
        Assert.Contains("facade.jpg", dto.Images);
        Assert.Contains("interior.jpg", dto.Images);
        Assert.DoesNotContain("menu_p1.jpg", dto.Images);

        Assert.Equal(2, dto.MenuImages.Count);
        Assert.Contains("menu_p1.jpg", dto.MenuImages);
        Assert.Contains("menu_p2.jpg", dto.MenuImages);

        Assert.Equal(4, dto.ServiceImages.Count);
        var menuItemsInDto = dto.ServiceImages.Where(i => i.IsMenu).ToList();
        Assert.Equal(2, menuItemsInDto.Count);
    }

    [Fact]
    public void CreateServiceValidator_ValidatesMenuImages_Correctly()
    {
        var validator = new CreateServiceValidator();

        var validCommand = new CreateServiceCommand
        {
            Title = "مطعم مميز",
            CategoryId = 4,
            CityId = 1,
            Images = new List<string> { "img1.jpg" },
            MenuImages = new List<string> { "menu1.jpg", "menu2.jpg" }
        };

        var validResult = validator.Validate(validCommand);
        Assert.True(validResult.IsValid);

        var invalidCommand = new CreateServiceCommand
        {
            Title = "مطعم مميز",
            CategoryId = 4,
            CityId = 1,
            MenuImages = Enumerable.Range(1, 16).Select(i => $"menu_{i}.jpg").ToList()
        };

        var invalidResult = validator.Validate(invalidCommand);
        Assert.False(invalidResult.IsValid);
        Assert.Contains(invalidResult.Errors, e => e.PropertyName == "MenuImages");
    }
}
