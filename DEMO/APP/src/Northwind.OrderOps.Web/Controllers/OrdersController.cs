using Microsoft.AspNetCore.Mvc;
using Northwind.OrderOps.Web.Domain;
using Northwind.OrderOps.Web.Features;
using Northwind.OrderOps.Web.Models;
using Northwind.OrderOps.Web.Services;

namespace Northwind.OrderOps.Web.Controllers;

[Route("orders")]
public sealed class OrdersController(
    OrderService orders,
    CatalogService catalog,
    AttachmentService attachments,
    FeatureGate features) : Controller
{
    private const int FormLines = 5;

    [HttpGet("")]
    public async Task<IActionResult> Index(string? status, string? customer, bool mine, CancellationToken cancellationToken)
    {
        var persona = features.Persona;
        var filterCustomer = mine ? persona.CustomerName : customer;
        var list = await orders.ListAsync(status, filterCustomer, cancellationToken: cancellationToken);

        return View(new OrdersIndexViewModel(list, status, customer, mine, persona));
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> Details(string id, bool placed, CancellationToken cancellationToken)
    {
        var order = OrderIds.IsValid(id) ? await orders.FindAsync(id, cancellationToken) : null;
        if (order is null)
        {
            return NotFound();
        }

        AttachmentInfo? attachment = null;
        if (!string.IsNullOrWhiteSpace(order.AttachmentFile))
        {
            await using var content = await attachments.OpenAsync(order.AttachmentFile, cancellationToken);
            attachment = content?.Info;
        }

        var products = (await catalog.ListAsync(cancellationToken)).ToDictionary(item => item.Sku, StringComparer.OrdinalIgnoreCase);
        return View(new OrderDetailsViewModel(order, attachment, products, placed && order.CreatedByThisApp));
    }

    /// <summary>The new-order page. With the <c>ExpressCheckoutUI</c> flag it is a prefilled one-page grid; without it a blank classic form.</summary>
    [HttpGet("new")]
    public async Task<IActionResult> New(string? sku, int? qty, string? from, CancellationToken cancellationToken)
    {
        var express = await features.UseAsync(FeatureNames.ExpressCheckoutUI, cancellationToken);
        var form = new OrderFormModel();
        string? prefilledFrom = null;

        if (express)
        {
            var latest = await orders.FindLatestForCustomerAsync(features.Persona.CustomerName, cancellationToken);
            form = OrderFormModel.ForCustomer(features.Persona, latest);

            var source = OrderIds.IsValid(from) ? await orders.FindAsync(from!, cancellationToken) : null;
            if (source is not null)
            {
                form.Lines = source.LineItems.Select(line => new OrderFormLine { Sku = line.Sku, Quantity = line.Quantity }).ToList();
                prefilledFrom = source.Id;
            }
        }

        if (!string.IsNullOrWhiteSpace(sku))
        {
            form.Lines.RemoveAll(line => string.Equals(line.Sku, sku, StringComparison.OrdinalIgnoreCase));
            form.Lines.Insert(0, new OrderFormLine { Sku = sku.Trim(), Quantity = qty is > 0 ? qty : 1 });
        }

        return await FormViewAsync(form, express, new Dictionary<string, string[]>(), prefilledFrom, cancellationToken);
    }

    /// <summary>Classic flow, step 1: check the form and show the priced review page.</summary>
    [HttpPost("review")]
    public async Task<IActionResult> Review(OrderFormModel form, CancellationToken cancellationToken)
    {
        var express = await features.IsEnabledAsync(FeatureNames.ExpressCheckoutUI, cancellationToken);
        var preview = await orders.PreviewAsync(form.ToRequest(dropRowsWithoutQuantity: false), cancellationToken);
        var errors = MergeBindingErrors(preview.Errors);

        if (!preview.Succeeded || errors.Count > 0)
        {
            return await FormViewAsync(form, express, errors, null, cancellationToken, StatusCodes.Status400BadRequest);
        }

        return View(new OrderReviewViewModel(form, preview.Value, string.IsNullOrWhiteSpace(form.AttachmentFile) ? null : form.AttachmentFile));
    }

    /// <summary>Both flows end here: express posts the grid directly, classic posts the review page.</summary>
    [HttpPost("place")]
    public async Task<IActionResult> Place(OrderFormModel form, CancellationToken cancellationToken)
    {
        var express = await features.IsEnabledAsync(FeatureNames.ExpressCheckoutUI, cancellationToken);
        var request = form.ToRequest(dropRowsWithoutQuantity: express);

        var result = await orders.PlaceAsync(request, features.Persona.Id, cancellationToken);
        var errors = MergeBindingErrors(result.Errors);

        if (!result.Succeeded || errors.Count > 0)
        {
            return await FormViewAsync(form, express, errors, null, cancellationToken, StatusCodes.Status400BadRequest);
        }

        return RedirectToAction(nameof(Details), new { id = result.Value.Id, placed = true });
    }

    private async Task<IActionResult> FormViewAsync(
        OrderFormModel form,
        bool express,
        IReadOnlyDictionary<string, string[]> errors,
        string? prefilledFrom,
        CancellationToken cancellationToken,
        int statusCode = StatusCodes.Status200OK)
    {
        if (!express)
        {
            while (form.Lines.Count < FormLines)
            {
                form.Lines.Add(new OrderFormLine());
            }
        }

        var items = await catalog.ListAsync(cancellationToken);
        var uploads = await attachments.ListAsync(cancellationToken);

        Response.StatusCode = statusCode;
        return View("New", new OrderFormViewModel(form, items, uploads, express, errors, prefilledFrom));
    }

    private Dictionary<string, string[]> MergeBindingErrors(IReadOnlyDictionary<string, string[]> serviceErrors)
    {
        var merged = serviceErrors.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);

        foreach (var (key, entry) in ModelState.Where(pair => pair.Value?.Errors.Count > 0))
        {
            merged.TryAdd(ToErrorKey(key), [entry!.Errors[0].ErrorMessage.Length > 0 ? entry.Errors[0].ErrorMessage : $"{key} is not valid."]);
        }

        return merged;
    }

    // Form fields are named Lines[0].Quantity; the service reports lines[0].quantity.
    private static string ToErrorKey(string key) => key.Length > 0 ? char.ToLowerInvariant(key[0]) + key[1..] : key;
}
