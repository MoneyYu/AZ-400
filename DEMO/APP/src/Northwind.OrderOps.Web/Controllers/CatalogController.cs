using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Northwind.OrderOps.Web.Configuration;
using Northwind.OrderOps.Web.Domain;
using Northwind.OrderOps.Web.Features;
using Northwind.OrderOps.Web.Models;
using Northwind.OrderOps.Web.Services;
using Northwind.Pricing;

namespace Northwind.OrderOps.Web.Controllers;

[Route("catalog")]
public sealed class CatalogController(
    CatalogService catalog,
    OrderService orders,
    FeatureGate features,
    RecommendationService recommendations,
    IOptionsMonitor<OrderOpsOptions> options) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(string? q, string? category, bool inStock, string? page, string? pageSize, CancellationToken cancellationToken)
    {
        var express = await features.UseAsync(FeatureNames.ExpressCheckoutUI, cancellationToken);
        var items = await catalog.SearchAsync(q, category, inStock, cancellationToken);
        var categories = await catalog.CategoriesAsync(cancellationToken);

        return View(new CatalogIndexViewModel(PagedResult<CatalogItem>.Create(items, page, pageSize, 24, 96), categories, q, category, inStock, express));
    }

    [HttpGet("{sku}")]
    public async Task<IActionResult> Details(string sku, CancellationToken cancellationToken)
    {
        var item = await catalog.FindAsync(sku, cancellationToken);
        if (item is null)
        {
            return NotFound();
        }

        var express = await features.UseAsync(FeatureNames.ExpressCheckoutUI, cancellationToken);
        var bulk = await features.UseAsync(FeatureNames.BulkDiscountCalculator, cancellationToken);
        var recent = (await orders.ListAsync(cancellationToken: cancellationToken))
            .Where(order => order.LineItems.Any(line => string.Equals(line.Sku, item.Sku, StringComparison.OrdinalIgnoreCase)))
            .Take(5)
            .ToList();

        await recommendations.ShadowAsync("catalog-details", item.Sku, cancellationToken);

        var maxPercent = Math.Clamp(options.CurrentValue.MaxBulkDiscountPercent, 0m, 100m);
        return View(new CatalogDetailsViewModel(item, recent, bulk, new BulkDiscountCalculator(maxPercent: maxPercent).Tiers, maxPercent, express));
    }
}
