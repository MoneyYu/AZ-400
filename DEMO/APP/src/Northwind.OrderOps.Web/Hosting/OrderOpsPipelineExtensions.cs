using Northwind.OrderOps.Web.Configuration;
using Northwind.OrderOps.Web.Health;
using Northwind.OrderOps.Web.Middleware;

namespace Northwind.OrderOps.Web.Hosting;

public static class OrderOpsPipelineExtensions
{
    /// <summary>
    /// Builds the request pipeline. Pages and API routes fail differently: pages show the error view (also for 404 and
    /// friends), API routes answer with <c>application/problem+json</c>. Health endpoints are mapped last and have no
    /// dependency on the diagnostics endpoint.
    /// </summary>
    public static WebApplication UseOrderOps(this WebApplication app, OrderOpsSettings settings)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(settings);

        app.UseWhen(IsApi, api =>
        {
            api.UseExceptionHandler();
            api.UseStatusCodePages();
        });

        app.UseWhen(IsPage, pages =>
        {
            pages.UseExceptionHandler("/error");
            pages.UseStatusCodePagesWithReExecute("/error/{0}");
        });

        app.UseMiddleware<SecurityHeadersMiddleware>();
        app.UseStaticFiles();
        app.UseMiddleware<RequestContextMiddleware>();
        app.UseRouting();

        if (settings.UseAppConfiguration)
        {
            app.UseAzureAppConfiguration();
        }

        app.MapControllers();
        app.MapHealthChecks("/health/live", HealthResponses.Live());
        app.MapHealthChecks("/health/ready", HealthResponses.Ready());

        return app;
    }

    private static bool IsApi(HttpContext context) => context.Request.Path.StartsWithSegments("/api");

    private static bool IsPage(HttpContext context) => !IsApi(context) && !context.Request.Path.StartsWithSegments("/health");
}
