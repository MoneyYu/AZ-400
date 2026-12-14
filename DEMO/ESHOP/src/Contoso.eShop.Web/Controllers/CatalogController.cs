using Contoso.eShop.Core;
using Contoso.eShop.Hosting;
using Contoso.eShop.Web.Models;
using Contoso.eShop.Web.Services;
using Microsoft.AspNetCore.Mvc;

namespace Contoso.eShop.Web.Controllers;

public sealed class CatalogController(IEshopStore store, FeatureFlags flags, EshopMetrics metrics) : Controller
{
    [HttpGet("/")]
    [HttpGet("/Catalog")]
    public async Task<IActionResult> Index(string? query, string? category, string? brand, string? sort, int page = 1, CancellationToken cancellationToken = default)
    {
        var products = await store.GetProductsAsync(cancellationToken);
        var result = CatalogQuery.Search(products, query, category, brand, sort, page, 24);
        return View(new CatalogPage(result,
            products.Select(item => item.Brand).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray(),
            products.Select(item => item.Category).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray(),
            query, brand, category, sort));
    }

    [HttpGet("/Catalog/Details/{sku}")]
    public async Task<IActionResult> Details(string sku, int page = 1, CancellationToken cancellationToken = default)
    {
        var model = await DetailsPageAsync(sku, page, new ReviewInput(), cancellationToken);
        return model is null ? NotFound() : View(model);
    }

    [HttpPost("/Catalog/Details/{sku}/Review")]
    public async Task<IActionResult> Review(string sku, ReviewInput review, CancellationToken cancellationToken)
    {
        var product = await store.GetProductAsync(sku, cancellationToken);
        if (product is null)
        {
            return NotFound();
        }

        if (!ModelState.IsValid)
        {
            var details = await DetailsPageAsync(sku, 1, review, cancellationToken);
            return View("Details", details);
        }

        await store.AddReviewAsync(new ProductReview("", product.Sku, review.ReviewerName.Trim(), review.Rating,
            review.Title.Trim(), review.Body.Trim(), DateOnly.FromDateTime(DateTime.UtcNow), false, 0), cancellationToken);
        return RedirectToAction(nameof(Details), new { sku = product.Sku });
    }

    private async Task<ProductDetailsPage?> DetailsPageAsync(string sku, int page, ReviewInput review, CancellationToken cancellationToken)
    {
        var product = await store.GetProductAsync(sku, cancellationToken);
        if (product is null)
        {
            return null;
        }

        var reviews = (await store.GetReviewsAsync(product.Sku, cancellationToken))
            .OrderByDescending(item => item.ReviewDate).ThenByDescending(item => item.Id, StringComparer.Ordinal).ToArray();
        var pages = Math.Max(1, (reviews.Length + 9) / 10);
        page = Math.Clamp(page, 1, pages);

        var persona = Personas.Current(HttpContext);
        if (flags.IsEnabled("DarkLaunchSimilarItems", persona))
        {
            using var activity = EshopMetrics.ActivitySource.StartActivity("eshop.similar_items.shadow");
            var candidates = (await store.GetProductsAsync(cancellationToken))
                .Where(item => !string.Equals(item.Sku, product.Sku, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(item.Category, product.Category, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(item => string.Equals(item.Brand, product.Brand, StringComparison.OrdinalIgnoreCase))
                .ThenBy(item => Math.Abs(item.UnitPrice - product.UnitPrice))
                .Take(5).Count();
            activity?.SetTag("candidates", candidates);
            metrics.Shadow(persona, candidates);
        }

        return new ProductDetailsPage(product,
            new PagedResult<ProductReview>(reviews.Skip((page - 1) * 10).Take(10).ToArray(), reviews.Length, page, 10),
            reviews.Length == 0 ? null : reviews.Average(item => item.Rating), review);
    }
}
