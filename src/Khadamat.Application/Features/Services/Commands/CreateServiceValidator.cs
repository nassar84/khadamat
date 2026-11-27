using FluentValidation;

namespace Khadamat.Application.Features.Services.Commands;

public class CreateServiceValidator : AbstractValidator<CreateServiceCommand>
{
    public CreateServiceValidator()
    {
        RuleFor(x => x.Title)
            .NotEmpty().WithMessage("اسم النشاط مطلوب.")
            .MinimumLength(2).WithMessage("اسم النشاط يجب أن يكون حرفين على الأقل.");

        RuleFor(x => x.CategoryId)
            .NotNull().WithMessage("الرجاء اختيار القسم الرئيسي.");

        RuleFor(x => x.CityId)
            .NotNull().WithMessage("الرجاء اختيار المدينة.")
            .GreaterThan(0).WithMessage("الرجاء اختيار المدينة.");

        RuleFor(x => x.Images)
            .Must(x => x == null || x.Count <= 10).WithMessage("لا يمكن إضافة أكثر من 10 صور.");

        RuleFor(x => x.MenuImages)
            .Must(x => x == null || x.Count <= 15).WithMessage("لا يمكن إضافة أكثر من 15 صورة للمنيو.");
    }
}
