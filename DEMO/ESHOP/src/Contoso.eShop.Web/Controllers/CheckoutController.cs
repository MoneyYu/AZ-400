using Contoso.eShop.Web.Models;
using Contoso.eShop.Web.Services;
using Microsoft.AspNetCore.Mvc;

namespace Contoso.eShop.Web.Controllers;

public sealed class CheckoutController(CheckoutService checkout, BasketService baskets) : Controller
{
    [HttpGet("/Checkout")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var basket = await baskets.GetPageAsync(HttpContext, cancellationToken);
        if (basket.Lines.Count == 0)
        {
            return Redirect("/Basket");
        }

        var ticket = checkout.Begin(HttpContext, basket);
        return View(new CheckoutPage(ticket.Variant, ticket.Preview, checkout.Protect(ticket), new CheckoutInput(), basket));
    }

    [HttpPost("/Checkout/Review")]
    public async Task<IActionResult> Review(string? ticket, CheckoutInput input, CancellationToken cancellationToken)
    {
        var decision = checkout.Read(HttpContext, ticket);
        if (decision is null || decision.Variant != "VariantA" || decision.Stage != "start")
        {
            return BadRequest();
        }

        var basket = await baskets.GetPageAsync(HttpContext, cancellationToken);
        if (!CheckoutService.Matches(decision, basket))
        {
            return Conflict("The basket or its pricing changed. Start checkout again.");
        }

        if (!ModelState.IsValid)
        {
            return View("Index", new CheckoutPage(decision.Variant, decision.Preview, ticket!, input, basket));
        }

        var reviewTicket = decision with { Stage = "review", Address = input };
        return View(new CheckoutPage(decision.Variant, decision.Preview, checkout.Protect(reviewTicket), input, basket));
    }

    [HttpPost("/Checkout/Place")]
    public async Task<IActionResult> Place(string? ticket, CheckoutInput input, CancellationToken cancellationToken)
    {
        var decision = checkout.Read(HttpContext, ticket);
        if (decision is null ||
            (decision.Variant == "VariantA" && (decision.Stage != "review" || decision.Address is null)) ||
            (decision.Variant == "VariantB" && decision.Stage != "start"))
        {
            return BadRequest();
        }

        var existing = await checkout.GetExistingAsync(HttpContext, decision, cancellationToken);
        if (existing is not null)
        {
            return Redirect($"/Orders/{existing.Id}");
        }

        if (decision.Variant == "VariantA")
        {
            input = decision.Address!;
            ModelState.Clear();
            TryValidateModel(input);
        }

        var basket = await baskets.GetPageAsync(HttpContext, cancellationToken);
        if (!CheckoutService.Matches(decision, basket))
        {
            existing = await checkout.GetExistingAsync(HttpContext, decision, cancellationToken);
            return existing is null
                ? Conflict("The basket or its pricing changed. Start checkout again.")
                : Redirect($"/Orders/{existing.Id}");
        }

        if (!ModelState.IsValid)
        {
            return View("Index", new CheckoutPage(decision.Variant, decision.Preview, ticket!, input, basket));
        }

        var order = await checkout.PlaceAsync(HttpContext, decision, input, cancellationToken);
        return order is null ? Conflict("The basket or its pricing changed. Start checkout again.") : Redirect($"/Orders/{order.Id}");
    }
}
