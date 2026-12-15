using Contoso.eShop.Core;
using Contoso.eShop.Web.Models;
using Microsoft.AspNetCore.Mvc;

namespace Contoso.eShop.Web.Controllers;

public sealed class AdminCatalogController(IEshopStore store) : Controller
{
    [HttpGet("/Admin/Catalog")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken) =>
        View(await store.GetProductsAsync(cancellationToken));

    [HttpGet("/Admin/Catalog/Create")]
    public IActionResult Create() => View("Form", new AdminProductPage(true, null, new ProductCreateInput()));

    [HttpPost("/Admin/Catalog/Create")]
    public async Task<IActionResult> Create(ProductCreateInput input, CancellationToken cancellationToken)
    {
        if (ModelState.IsValid && await store.GetProductAsync(input.Sku, cancellationToken) is not null)
        {
            ModelState.AddModelError(nameof(input.Sku), "That SKU already exists.");
        }

        if (!ModelState.IsValid)
        {
            return View("Form", new AdminProductPage(true, null, input));
        }

        await store.SaveProductAsync(new CatalogItem($"ESH-CAT-{Guid.NewGuid():N}", input.Sku.Trim().ToUpperInvariant(),
            input.Name.Trim(), input.Brand.Trim(), input.Category.Trim(), input.Description.Trim(), input.UnitPrice,
            input.StockOnHand, input.ReorderPoint, input.LeadTimeDays, "catalog-placeholder.svg"), cancellationToken);
        return RedirectToAction(nameof(Index));
    }

    [HttpGet("/Admin/Catalog/Edit/{sku}")]
    public async Task<IActionResult> Edit(string sku, CancellationToken cancellationToken)
    {
        var product = await store.GetProductAsync(sku, cancellationToken);
        return product is null ? NotFound() : View("Form", Page(product));
    }

    [HttpPost("/Admin/Catalog/Edit/{sku}")]
    public async Task<IActionResult> Edit(string sku, ProductEditInput input, CancellationToken cancellationToken)
    {
        var product = await store.GetProductAsync(sku, cancellationToken);
        if (product is null)
        {
            return NotFound();
        }

        if (!ModelState.IsValid)
        {
            var page = Page(product);
            page.Input.Name = input.Name;
            page.Input.UnitPrice = input.UnitPrice;
            page.Input.StockOnHand = input.StockOnHand;
            page.Input.ReorderPoint = input.ReorderPoint;
            page.Input.LeadTimeDays = input.LeadTimeDays;
            return View("Form", page);
        }

        await store.SaveProductAsync(product with
        {
            Name = input.Name.Trim(),
            UnitPrice = input.UnitPrice,
            StockOnHand = input.StockOnHand,
            ReorderPoint = input.ReorderPoint,
            LeadTimeDays = input.LeadTimeDays,
        }, cancellationToken);
        return RedirectToAction(nameof(Index));
    }

    private static AdminProductPage Page(CatalogItem product) =>
        new(false, product.Sku, new ProductCreateInput
        {
            Sku = product.Sku,
            Name = product.Name,
            Brand = product.Brand,
            Category = product.Category,
            Description = product.Description,
            UnitPrice = product.UnitPrice,
            StockOnHand = product.StockOnHand,
            ReorderPoint = product.ReorderPoint,
            LeadTimeDays = product.LeadTimeDays,
        });
}
