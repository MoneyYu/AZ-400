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
    FeatureGate features,
    CheckoutExperiment experiment) : Controller
{
    private const int FormLines = 5;

    [HttpGet("")]
    public async Task<IActionResult> Index(string? status, string? customer, bool mine, string? page, string? pageSize, CancellationToken cancellationToken)
    {
        var persona = features.Persona;
        var filterCustomer = mine ? persona.CustomerName : customer;
        var list = await orders.ListAsync(status, filterCustomer, cancellationToken: cancellationToken);

        return View(new OrdersIndexViewModel(PagedResult<Order>.Create(list, page, pageSize, 25, 100), status, customer, mine, persona));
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

    /// <summary>The new-order page uses the experiment assignment, or the feature flag when the experiment is off.</summary>
    [HttpGet("new")]
    public async Task<IActionResult> New(string? sku, int? qty, string? from, CancellationToken cancellationToken)
    {
        var decision = await experiment.DecideAsync(HttpContext, true, cancellationToken);
        var express = decision.Express;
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

        var view = await FormViewAsync(form, decision, new Dictionary<string, string[]>(), prefilledFrom, cancellationToken);
        experiment.Impression(decision);
        return view;
    }

    /// <summary>Classic flow, step 1: check the form and show the priced review page.</summary>
    [HttpPost("review")]
    public async Task<IActionResult> Review(OrderFormModel form, CancellationToken cancellationToken)
    {
        var decision = await experiment.DecideAsync(HttpContext, false, cancellationToken);
        if (decision.Express && (decision.Enabled || decision.PreviewVariant is not null))
        {
            return await FormViewAsync(form, decision, new Dictionary<string, string[]>
            {
                ["checkout"] = ["Express checkout does not have a review step."],
            }, null, cancellationToken, StatusCodes.Status400BadRequest);
        }

        var preview = await orders.PreviewAsync(form.ToRequest(dropRowsWithoutQuantity: false), cancellationToken);
        var errors = MergeBindingErrors(preview.Errors);

        if (!preview.Succeeded || errors.Count > 0)
        {
            return await FormViewAsync(form, decision, errors, null, cancellationToken, StatusCodes.Status400BadRequest);
        }

        return View(new OrderReviewViewModel(
            form,
            preview.Value,
            string.IsNullOrWhiteSpace(form.AttachmentFile) ? null : form.AttachmentFile,
            decision.PreviewVariant,
            decision.Enabled ? decision.RunId : null));
    }

    /// <summary>Both flows end here: express posts the grid directly, classic posts the review page.</summary>
    [HttpPost("place")]
    public async Task<IActionResult> Place(OrderFormModel form, CancellationToken cancellationToken)
    {
        var decision = await experiment.DecideAsync(HttpContext, false, cancellationToken);
        var bindingErrors = MergeBindingErrors(new Dictionary<string, string[]>());
        if (bindingErrors.Count > 0)
        {
            return await FormViewAsync(form, decision, bindingErrors, null, cancellationToken, StatusCodes.Status400BadRequest);
        }

        var request = form.ToRequest(dropRowsWithoutQuantity: decision.Express);

        var result = await orders.PlaceAsync(request, features.Persona.Id, cancellationToken);
        var errors = MergeBindingErrors(result.Errors);

        if (!result.Succeeded || errors.Count > 0)
        {
            return await FormViewAsync(form, decision, errors, null, cancellationToken, StatusCodes.Status400BadRequest);
        }

        experiment.Conversion(decision, result.Value.Total);
        return RedirectToAction(nameof(Details), new { id = result.Value.Id, placed = true });
    }

    private async Task<IActionResult> FormViewAsync(
        OrderFormModel form,
        CheckoutDecision decision,
        IReadOnlyDictionary<string, string[]> errors,
        string? prefilledFrom,
        CancellationToken cancellationToken,
        int statusCode = StatusCodes.Status200OK)
    {
        if (!decision.Express)
        {
            while (form.Lines.Count < FormLines)
            {
                form.Lines.Add(new OrderFormLine());
            }
        }

        var items = await catalog.ListAsync(cancellationToken);
        var uploads = await attachments.ListAsync(cancellationToken);

        Response.StatusCode = statusCode;
        return View("New", new OrderFormViewModel(
            form,
            items,
            uploads,
            decision.Express,
            errors,
            prefilledFrom,
            decision.PreviewVariant,
            decision.Enabled ? decision.RunId : null));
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
