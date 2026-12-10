using Microsoft.AspNetCore.Mvc;
using Northwind.OrderOps.Web.Domain;
using Northwind.OrderOps.Web.Features;
using Northwind.OrderOps.Web.Models;
using Northwind.OrderOps.Web.Services;

namespace Northwind.OrderOps.Web.Controllers.Api;

[ApiController]
[Route("api/orders")]
[IgnoreAntiforgeryToken]
public sealed class OrdersApiController(OrderService orders, FeatureGate features) : ControllerBase
{
    /// <summary>Newest orders first. Filters: <c>status</c>, <c>customer</c> (contains), <c>take</c>.</summary>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<Order>>> List(
        [FromQuery] string? status,
        [FromQuery] string? customer,
        [FromQuery, ModelBinder(BinderType = typeof(PageAwareTakeBinder))] int? take,
        [FromQuery] string? page,
        [FromQuery] string? pageSize,
        CancellationToken cancellationToken)
    {
        if (Request.Query.ContainsKey("page"))
        {
            var filtered = await orders.ListAsync(status, customer, cancellationToken: cancellationToken);
            var paged = PagedResult<Order>.Create(filtered, page, pageSize, 25, 100);
            paged.WriteHeaders(Response.Headers);
            return Ok(paged.Items);
        }

        var result = await orders.ListAsync(status, customer, take is > 0 ? Math.Min(take.Value, 500) : null, cancellationToken);
        Response.Headers["X-Total-Count"] = result.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return Ok(result);
    }

    [HttpGet("{id}")]
    public async Task<ActionResult<Order>> Get(string id, CancellationToken cancellationToken)
    {
        var order = OrderIds.IsValid(id) ? await orders.FindAsync(id, cancellationToken) : null;
        return order is null
            ? NotFound(new ProblemDetails { Title = "Order not found", Detail = $"No order has the id '{id}'.", Status = StatusCodes.Status404NotFound })
            : Ok(order);
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] OrderApiRequest? request, CancellationToken cancellationToken)
    {
        if (request is null)
        {
            return ValidationProblem(new ValidationProblemDetails(new Dictionary<string, string[]> { ["body"] = ["A JSON order is required."] }));
        }

        var name = request.CustomerName ?? request.Customer;
        var latest = string.IsNullOrWhiteSpace(name) ? null : await orders.FindLatestForCustomerAsync(name.Trim(), cancellationToken);

        var result = await orders.PlaceAsync(request.ToRequest(latest), features.Persona.Id, cancellationToken);
        if (!result.Succeeded)
        {
            return ValidationProblem(new ValidationProblemDetails(result.Errors.ToDictionary(pair => pair.Key, pair => pair.Value)));
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value.Id }, result.Value);
    }

    /// <summary>Prices a basket with the same rules as an order, without storing it. The express form calls this while the user types.</summary>
    [HttpPost("quote")]
    public async Task<IActionResult> Quote([FromBody] QuoteApiRequest? request, CancellationToken cancellationToken)
    {
        var lines = request?.Lines?.Select(line => line.ToLine()).ToList();
        var result = await orders.QuoteAsync(lines, request?.TaxRegion, cancellationToken);

        return result.Succeeded
            ? Ok(QuoteResponse.From(result.Value))
            : ValidationProblem(new ValidationProblemDetails(result.Errors.ToDictionary(pair => pair.Key, pair => pair.Value)));
    }
}
