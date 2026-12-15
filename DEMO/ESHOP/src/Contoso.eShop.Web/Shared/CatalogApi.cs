using Contoso.eShop.Core;

namespace Contoso.eShop.Hosting;

public static class CatalogApi
{
    public static IEndpointRouteBuilder MapEshopCatalogApi(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/catalog", async (HttpContext context, IEshopStore store, CancellationToken cancellationToken) =>
        {
            var query = context.Request.Query;
            var result = CatalogQuery.Search(
                await store.GetProductsAsync(cancellationToken), query["query"], query["category"], query["brand"], query["sort"],
                ParsePositive(query["page"], 1), ParsePositive(query["pageSize"], 24));
            AddPageHeaders(context, result);
            return Results.Ok(result.Items);
        });

        endpoints.MapGet("/api/catalog/{sku}", async (string sku, IEshopStore store, CancellationToken cancellationToken) =>
        {
            var item = await store.GetProductAsync(sku, cancellationToken);
            return item is null ? Results.NotFound() : Results.Ok(item);
        });

        endpoints.MapGet("/api/brands", async (IEshopStore store, CancellationToken cancellationToken) =>
            (await store.GetProductsAsync(cancellationToken))
                .Select(item => item.Brand).Distinct(StringComparer.OrdinalIgnoreCase)
                .Order(StringComparer.OrdinalIgnoreCase).Select(name => new CatalogBrand(name, name)).ToArray());

        endpoints.MapGet("/api/types", async (IEshopStore store, CancellationToken cancellationToken) =>
            (await store.GetProductsAsync(cancellationToken))
                .Select(item => item.Category).Distinct(StringComparer.OrdinalIgnoreCase)
                .Order(StringComparer.OrdinalIgnoreCase).Select(name => new CatalogType(name, name)).ToArray());

        endpoints.MapGet("/api/orders", async (HttpContext context, IEshopStore store, CancellationToken cancellationToken) =>
        {
            var query = context.Request.Query;
            var result = OrderQuery.Search(await store.GetOrdersAsync(cancellationToken), query["query"], query["status"],
                ParsePositive(query["page"], 1), ParsePositive(query["pageSize"], 25));
            AddPageHeaders(context, result);
            return Results.Ok(result.Items);
        });

        endpoints.MapGet("/api/orders/{id}", async (string id, IEshopStore store, CancellationToken cancellationToken) =>
        {
            var order = await store.GetOrderAsync(id, cancellationToken);
            return order is null ? Results.NotFound() : Results.Ok(order);
        });

        endpoints.MapGet("/api/reviews/{sku}", async (string sku, IEshopStore store, CancellationToken cancellationToken) =>
        {
            if (await store.GetProductAsync(sku, cancellationToken) is null)
            {
                return Results.NotFound();
            }

            return Results.Ok(await store.GetReviewsAsync(sku, cancellationToken));
        });
        return endpoints;
    }

    private static int ParsePositive(string? value, int fallback) =>
        int.TryParse(value, out var number) && number > 0 ? number : fallback;

    private static void AddPageHeaders<T>(HttpContext context, PagedResult<T> result)
    {
        context.Response.Headers["X-Total-Count"] = result.TotalCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
        context.Response.Headers["X-Page"] = result.Page.ToString(System.Globalization.CultureInfo.InvariantCulture);
        context.Response.Headers["X-Page-Size"] = result.PageSize.ToString(System.Globalization.CultureInfo.InvariantCulture);
        context.Response.Headers["X-Total-Pages"] = result.TotalPages.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }
}
