using Contoso.eShop.Hosting;
using Contoso.eShop.Infrastructure;
using Contoso.eShop.Web.Services;
using Microsoft.AspNetCore.Mvc;

namespace Contoso.eShop.Web;

public partial class Program
{
    public static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.WebHost.ConfigureKestrel(options => options.AddServerHeader = false);
        builder.AddEshopConfiguration();
        builder.Services.AddEshopInfrastructure(builder.Configuration, builder.Environment);
        builder.AddEshopHosting(typeof(Program).Assembly);
        builder.Services.AddEshopDataProtection(builder.Configuration);
        builder.Services.AddSingleton<VisitorSession>();
        builder.Services.AddSingleton<VisitorOperationLocks>();
        builder.Services.AddSingleton<BasketService>();
        builder.Services.AddSingleton<CheckoutService>();
        builder.Services.AddControllersWithViews(options => options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute()));
        var app = builder.Build();
        app.UseRequestLocalization(new RequestLocalizationOptions()
            .SetDefaultCulture("en-US")
            .AddSupportedCultures("en-US")
            .AddSupportedUICultures("en-US"));
        app.UseStaticFiles();
        app.UseRouting();
        app.UseEshopTelemetry();
        app.MapControllers();
        app.MapEshopCatalogApi();
        app.MapEshopDiagnostics();
        app.MapEshopHealth();
        app.MapOpenApi();
        app.Run();
    }
}
