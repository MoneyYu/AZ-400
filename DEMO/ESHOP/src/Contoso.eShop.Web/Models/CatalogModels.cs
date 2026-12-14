using System.ComponentModel.DataAnnotations;
using Contoso.eShop.Core;

namespace Contoso.eShop.Web.Models;

public sealed record CatalogPage(
    PagedResult<CatalogItem> Products,
    IReadOnlyList<string> Brands,
    IReadOnlyList<string> Categories,
    string? Query,
    string? Brand,
    string? Category,
    string? Sort);

public sealed record ProductDetailsPage(
    CatalogItem Product,
    PagedResult<ProductReview> Reviews,
    double? AverageRating,
    ReviewInput Review);

public sealed class ReviewInput
{
    [Required, StringLength(80)]
    public string ReviewerName { get; set; } = "";

    [Range(1, 5)]
    public int Rating { get; set; }

    [Required, StringLength(120)]
    public string Title { get; set; } = "";

    [Required, StringLength(2000, MinimumLength = 3)]
    public string Body { get; set; } = "";
}
