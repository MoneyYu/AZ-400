using Microsoft.AspNetCore.Mvc;
using Northwind.OrderOps.Web.Domain;
using Northwind.OrderOps.Web.Models;
using Northwind.OrderOps.Web.Services;

namespace Northwind.OrderOps.Web.Controllers.Api;

/// <summary>The product catalog. <c>/api/products</c> is an alias of <c>/api/catalog</c>.</summary>
[ApiController]
[Route("api")]
public sealed class CatalogApiController(CatalogService catalog) : ControllerBase
{
    [HttpGet("catalog")]
    [HttpGet("products")]
    public async Task<ActionResult<IReadOnlyList<CatalogItem>>> List(
        [FromQuery] string? q,
        [FromQuery] string? category,
        [FromQuery] bool inStock,
        [FromQuery] string? page,
        [FromQuery] string? pageSize,
        CancellationToken cancellationToken)
    {
        var items = await catalog.SearchAsync(q, category, inStock, cancellationToken);
        if (Request.Query.ContainsKey("page"))
        {
            var result = PagedResult<CatalogItem>.Create(items, page, pageSize, 24, 96);
            result.WriteHeaders(Response.Headers);
            return Ok(result.Items);
        }

        Response.Headers["X-Total-Count"] = items.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return Ok(items);
    }

    [HttpGet("catalog/{sku}")]
    [HttpGet("products/{sku}")]
    public async Task<ActionResult<CatalogItem>> Get(string sku, CancellationToken cancellationToken)
    {
        var item = await catalog.FindAsync(sku, cancellationToken);
        return item is null ? NotFound(new ProblemDetails { Title = "Product not found", Detail = $"No catalog item has the SKU '{sku}'.", Status = StatusCodes.Status404NotFound }) : Ok(item);
    }
}
