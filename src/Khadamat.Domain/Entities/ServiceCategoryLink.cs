using Khadamat.Domain.Common;

namespace Khadamat.Domain.Entities;

public class ServiceCategoryLink : BaseEntity
{
    public int ServiceId { get; private set; }
    public int? MainCategoryId { get; private set; }
    public int? CategoryId { get; private set; }
    public int? SubCategoryId { get; private set; }

    public Service Service { get; private set; } = null!;
    public MainCategory? MainCategory { get; private set; }
    public Category? Category { get; private set; }
    public SubCategory? SubCategory { get; private set; }

    private ServiceCategoryLink() { }

    public ServiceCategoryLink(int serviceId, int? mainCategoryId, int? categoryId, int? subCategoryId)
    {
        ServiceId = serviceId;
        MainCategoryId = mainCategoryId;
        CategoryId = categoryId;
        SubCategoryId = subCategoryId;
    }
}
