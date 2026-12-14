using Contoso.eShop.Hosting;
using Contoso.eShop.Infrastructure;

namespace Contoso.eShop.PublicApi;

public partial class Program
{
    public static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.AddEshopConfiguration();
        builder.Services.AddEshopInfrastructure(builder.Configuration, builder.Environment);
        builder.AddEshopHosting(typeof(Program).Assembly);
        var app = builder.Build();
        app.UseRouting();
        app.UseEshopTelemetry();
        app.MapEshopCatalogApi();
        app.MapEshopDiagnostics();
        app.MapEshopHealth();
        app.MapOpenApi();
        app.Run();
    }
}
