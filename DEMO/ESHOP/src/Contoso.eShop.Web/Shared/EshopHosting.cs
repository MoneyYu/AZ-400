using System.Diagnostics;
using System.Reflection;
using Azure.Monitor.OpenTelemetry.AspNetCore;
using Contoso.eShop.Core;
using Contoso.eShop.Infrastructure;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Contoso.eShop.Hosting;

public static class EshopHosting
{
    public static void AddEshopConfiguration(this WebApplicationBuilder builder)
    {
        var local = Path.Combine(builder.Environment.ContentRootPath, "featureflags.local.json");
        var shared = Path.GetFullPath(Path.Combine(builder.Environment.ContentRootPath, "..", "Contoso.eShop.Web", "featureflags.local.json"));
        var configured = builder.Configuration["EShop:FeatureFlagsFile"];
        var path = !string.IsNullOrWhiteSpace(configured)
            ? Path.GetFullPath(configured, builder.Environment.ContentRootPath)
            : File.Exists(local) ? local : File.Exists(shared) ? shared : Path.Combine(AppContext.BaseDirectory, "featureflags.local.json");

        builder.Configuration.AddJsonFile(path, optional: string.IsNullOrWhiteSpace(configured), reloadOnChange: true);
        var source = builder.Configuration.Sources[^1];
        builder.Configuration.Sources.RemoveAt(builder.Configuration.Sources.Count - 1);
        builder.Configuration.Sources.Insert(0, source);
    }

    public static void AddEshopHosting(this WebApplicationBuilder builder, Assembly entryAssembly)
    {
        builder.Services.AddSingleton(serviceProvider =>
            BuildInfo.Create(serviceProvider.GetRequiredService<IConfiguration>(), entryAssembly));
        builder.Services.AddSingleton<FeatureFlags>();
        builder.Services.AddSingleton<EshopMetrics>();
        builder.Services.AddSingleton<ExperimentSummary>();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddHealthChecks().AddCheck<EshopReadinessCheck>("storage", tags: ["ready"], timeout: TimeSpan.FromSeconds(10));
        builder.Services.AddOpenApi();

        var telemetry = builder.Services.AddOpenTelemetry();
        telemetry.ConfigureResource(resource => resource.AddService("contoso-eshop", serviceNamespace: "contoso"));
        telemetry.WithTracing(tracing => tracing.AddSource(EshopMetrics.InstrumentationName));
        telemetry.WithMetrics(metrics => metrics.AddMeter(EshopMetrics.InstrumentationName));

        var connectionString = builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"];
        if (!string.IsNullOrWhiteSpace(connectionString))
        {
            telemetry.UseAzureMonitor(options => options.ConnectionString = connectionString);
        }
        else
        {
            telemetry.WithTracing(tracing => tracing.AddAspNetCoreInstrumentation());
            telemetry.WithMetrics(metrics => metrics.AddAspNetCoreInstrumentation());
        }

        if (builder.Configuration.GetValue<bool>("Telemetry:ConsoleExporter"))
        {
            telemetry.WithTracing(tracing => tracing.AddConsoleExporter());
            telemetry.WithMetrics(metrics => metrics.AddConsoleExporter());
        }
    }

    public static void UseEshopTelemetry(this WebApplication app)
    {
        app.Use(async (context, next) =>
        {
            if (context.Request.Path.StartsWithSegments("/health"))
            {
                await next();
                return;
            }

            var build = context.RequestServices.GetRequiredService<BuildInfo>();
            Activity.Current?.SetTag("slot", build.SlotRole);
            Activity.Current?.SetTag("version", build.Version);
            Activity.Current?.SetTag("gitSha", build.GitSha);
            Activity.Current?.SetTag("persona", Personas.Current(context));
            try
            {
                await next();
            }
            finally
            {
                context.RequestServices.GetRequiredService<EshopMetrics>().Request(context);
            }
        });
    }

    public static void MapEshopHealth(this WebApplication app)
    {
        app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
        var ready = new HealthCheckOptions { Predicate = registration => registration.Tags.Contains("ready") };
        app.MapHealthChecks("/health/ready", ready);
        app.MapHealthChecks("/health", ready);
    }
}

public sealed class EshopReadinessCheck(IEshopStore store, EshopDataPaths paths) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            var seedFiles = new[] { "catalog.json", "orders.json", "reviews.json" };
            if (seedFiles.Any(name => !File.Exists(Path.Combine(paths.SeedDirectory, name))))
            {
                return HealthCheckResult.Unhealthy("Required seed data is unavailable.");
            }

            if (store is LocalJsonStore)
            {
                Directory.CreateDirectory(paths.StateDataPath);
                var probePath = Path.Combine(paths.StateDataPath, $".readiness-{Guid.NewGuid():N}");
                await using var probe = new FileStream(probePath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                    1, FileOptions.Asynchronous | FileOptions.DeleteOnClose);
                await probe.WriteAsync(new byte[] { 0 }, cancellationToken);
            }

            var products = await store.GetProductsAsync(cancellationToken);
            return products.Count > 0
                ? HealthCheckResult.Healthy("Storage and catalog are available.")
                : HealthCheckResult.Unhealthy("The catalog is empty.");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return HealthCheckResult.Unhealthy("Storage is unavailable.", exception);
        }
    }
}
