using System.ComponentModel.DataAnnotations;

namespace Contoso.eShop.Web.Models;

public class ProductEditInput
{
    [Required, StringLength(120)]
    public string Name { get; set; } = "";

    [Range(typeof(decimal), "0.01", "1000000")]
    public decimal UnitPrice { get; set; }

    [Range(0, 1000000)]
    public int StockOnHand { get; set; }

    [Range(0, 1000000)]
    public int ReorderPoint { get; set; }

    [Range(0, 3650)]
    public int LeadTimeDays { get; set; }
}

public sealed class ProductCreateInput : ProductEditInput
{
    [Required, StringLength(50), RegularExpression("^[A-Za-z0-9][A-Za-z0-9_-]*$")]
    public string Sku { get; set; } = "";

    [Required, StringLength(80)]
    public string Brand { get; set; } = "";

    [Required, StringLength(80)]
    public string Category { get; set; } = "";

    [Required, StringLength(2000)]
    public string Description { get; set; } = "";
}

public sealed record AdminProductPage(bool Creating, string? Sku, ProductCreateInput Input);
