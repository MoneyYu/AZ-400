using Contoso.eShop.Core;
using Contoso.eShop.Web.Services;
using Microsoft.AspNetCore.Mvc;

namespace Contoso.eShop.Web.Controllers;

public sealed class BasketController(IEshopStore store, VisitorSession visitor, BasketService baskets, VisitorOperationLocks locks) : Controller
{
    [HttpGet("/Basket")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken) =>
        View(await baskets.GetPageAsync(HttpContext, cancellationToken));

    [HttpPost("/Basket/Add")]
    public async Task<IActionResult> Add(string? sku, int quantity, string? returnUrl, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(sku) || quantity is < 1 or > 99)
        {
            return BadRequest();
        }

        var visitorId = visitor.GetId(HttpContext);
        return await locks.RunAsync<IActionResult>(visitorId, async () =>
        {
            var product = await store.GetProductAsync(sku, cancellationToken);
            if (product is null)
            {
                return NotFound();
            }

            var basket = await store.GetBasketAsync(visitorId, cancellationToken);
            var existing = basket.Items.FirstOrDefault(item => string.Equals(item.Sku, product.Sku, StringComparison.OrdinalIgnoreCase));
            var updatedQuantity = (long)(existing?.Quantity ?? 0) + quantity;
            if (updatedQuantity > Math.Min(99, product.StockOnHand))
            {
                return BadRequest("Quantity exceeds available stock.");
            }

            var items = basket.Items.Where(item => !string.Equals(item.Sku, product.Sku, StringComparison.OrdinalIgnoreCase))
                .Append(new BasketItem(product.Sku, (int)updatedQuantity)).ToArray();
            await store.SaveBasketAsync(basket with { Items = items }, cancellationToken);
            return LocalRedirect(Url.IsLocalUrl(returnUrl) ? returnUrl! : "/Basket");
        }, cancellationToken);
    }

    [HttpPost("/Basket/Update")]
    public async Task<IActionResult> Update(string? sku, int quantity, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(sku) || quantity is < 0 or > 99)
        {
            return BadRequest();
        }

        var visitorId = visitor.GetId(HttpContext);
        return await locks.RunAsync<IActionResult>(visitorId, async () =>
        {
            var product = await store.GetProductAsync(sku, cancellationToken);
            if (product is null)
            {
                return NotFound();
            }

            if (quantity > product.StockOnHand)
            {
                return BadRequest("Quantity exceeds available stock.");
            }

            var basket = await store.GetBasketAsync(visitorId, cancellationToken);
            if (!basket.Items.Any(item => string.Equals(item.Sku, product.Sku, StringComparison.OrdinalIgnoreCase)))
            {
                return NotFound();
            }

            var items = basket.Items.Where(item => !string.Equals(item.Sku, product.Sku, StringComparison.OrdinalIgnoreCase)).ToList();
            if (quantity > 0)
            {
                items.Add(new BasketItem(product.Sku, quantity));
            }

            await store.SaveBasketAsync(basket with { Items = items }, cancellationToken);
            return RedirectToAction(nameof(Index));
        }, cancellationToken);
    }

    [HttpPost("/Basket/Remove")]
    public async Task<IActionResult> Remove(string? sku, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(sku))
        {
            return BadRequest();
        }

        var visitorId = visitor.GetId(HttpContext);
        return await locks.RunAsync<IActionResult>(visitorId, async () =>
        {
            var basket = await store.GetBasketAsync(visitorId, cancellationToken);
            var items = basket.Items.Where(item => !string.Equals(item.Sku, sku, StringComparison.OrdinalIgnoreCase)).ToArray();
            await store.SaveBasketAsync(basket with { Items = items }, cancellationToken);
            return RedirectToAction(nameof(Index));
        }, cancellationToken);
    }

    [HttpPost("/Basket/Promo")]
    public IActionResult Promo(string? code)
    {
        if (string.IsNullOrWhiteSpace(code) || string.Equals(code.Trim(), BasketService.PromoCode, StringComparison.OrdinalIgnoreCase))
        {
            BasketService.SetPromo(HttpContext, string.IsNullOrWhiteSpace(code) ? null : BasketService.PromoCode);
        }
        else
        {
            TempData["BasketError"] = "That promo code is not recognized.";
        }

        return RedirectToAction(nameof(Index));
    }
}
