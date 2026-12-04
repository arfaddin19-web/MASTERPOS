using MasterPOS.Domain.Common;

namespace MasterPOS.Domain.Masters;

public class ProductGroup : CompanyOwnedEntity
{
    public string Name { get; set; } = null!;
    /// <summary>A sequential numeric code assigned per company on creation
    /// (1, 2, 3, …). Used as the product-item-code prefix — product 1.1
    /// means group code 1, first product.</summary>
    public int Code { get; set; }

    public ICollection<Product> Products { get; set; } = new List<Product>();
}
