using System.Diagnostics;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc.Controllers;
using Northwind.OrderOps.Web.Configuration;
using Northwind.OrderOps.Web.Features;
using Northwind.OrderOps.Web.Telemetry;

namespace Northwind.OrderOps.Web.Middleware;

/// <summary>
/// Remembers the demo persona (<c>?persona=beta</c> becomes a cookie), tags the request with slot, version and commit
/// for tracing, adds version headers to every response and counts traffic. Health probes are left out of the traffic
/// numbers so a probe cannot hide a real traffic drop.
/// </summary>
public sealed class RequestContextMiddleware(RequestDelegate next, BuildInfo build, OrderOpsMetrics metrics, ILogger<RequestContextMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var persona = DemoPersonas.Resolve(context);
        RememberPersona(context);

        Activity.Current?.SetTag("slot", build.Slot);
        Activity.Current?.SetTag("version", build.Version);
        Activity.Current?.SetTag("gitSha", build.GitShaShort);
        Activity.Current?.SetTag("persona", persona.Id);

        context.Response.OnStarting(() =>
        {
            var headers = context.Response.Headers;
            headers["X-App-Version"] = build.Version;
            headers["X-App-Commit"] = build.GitShaShort;
            headers["X-App-Slot"] = build.Slot;
            headers["X-Demo-Persona"] = persona.Id;
            return Task.CompletedTask;
        });

        using var scope = logger.BeginScope(new Dictionary<string, object?>
        {
            ["slot"] = build.Slot,
            ["version"] = build.Version,
            ["gitSha"] = build.GitShaShort,
            ["persona"] = persona.Id,
        });

        // An unhandled exception leaves the status at 200 until the exception handler runs, so assume 500.
        var statusCode = StatusCodes.Status500InternalServerError;
        try
        {
            await next(context);
            statusCode = context.Response.StatusCode;
        }
        finally
        {
            if (ShouldCount(context))
            {
                metrics.Request(DescribeRoute(context), context.Request.Method, statusCode, persona.Id);
            }
        }
    }

    private static void RememberPersona(HttpContext context)
    {
        if (DemoPersonas.FromQuery(context) is not { } requested)
        {
            return;
        }

        context.Response.Cookies.Append(DemoPersonas.CookieName, requested.Id, new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Lax,
            Secure = context.Request.IsHttps,
            IsEssential = true,
            MaxAge = TimeSpan.FromDays(30),
            Path = "/",
        });
    }

    // The exception handler and the status code pages run the pipeline a second time for the error view; the first pass already counted.
    private static bool ShouldCount(HttpContext context) =>
        !context.Request.Path.StartsWithSegments("/health")
        && context.Features.Get<IExceptionHandlerFeature>() is null
        && context.Features.Get<IStatusCodeReExecuteFeature>() is null;

    private static string DescribeRoute(HttpContext context)
    {
        var endpoint = context.GetEndpoint();
        if (endpoint?.Metadata.GetMetadata<ControllerActionDescriptor>() is { } action)
        {
            return $"{action.ControllerName}.{action.ActionName}";
        }

        return (endpoint as RouteEndpoint)?.RoutePattern.RawText ?? "unmatched";
    }
}
