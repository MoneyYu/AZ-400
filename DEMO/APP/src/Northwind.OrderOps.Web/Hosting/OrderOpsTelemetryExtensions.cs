using Azure.Monitor.OpenTelemetry.AspNetCore;
using Northwind.OrderOps.Web.Configuration;
using Northwind.OrderOps.Web.Telemetry;
using OpenTelemetry;
using OpenTelemetry.Instrumentation.AspNetCore;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Northwind.OrderOps.Web.Hosting;

public static class OrderOpsTelemetryExtensions
{
    public const string ServiceName = "northwind-orderops";

    /// <summary>
    /// Traces and metrics through OpenTelemetry. The Azure Monitor exporter is added only when
    /// <c>APPLICATIONINSIGHTS_CONNECTION_STRING</c> (or <c>OrderOps:ApplicationInsights:ConnectionString</c>) is set;
    /// otherwise the app only emits telemetry in-process, and <c>Telemetry:ConsoleExporter=true</c> prints it.
    /// </summary>
    public static WebApplicationBuilder AddOrderOpsTelemetry(this WebApplicationBuilder builder, OrderOpsSettings settings)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(settings);

        var build = BuildInfo.Create(builder.Configuration, builder.Environment.EnvironmentName);

        // Probes arrive every few seconds; they would drown the requests worth looking at.
        builder.Services.Configure<AspNetCoreTraceInstrumentationOptions>(options =>
            options.Filter = context => !context.Request.Path.StartsWithSegments("/health"));
        builder.Services.Configure<OpenTelemetryLoggerOptions>(options =>
        {
            options.IncludeScopes = true;
            options.IncludeFormattedMessage = true;
        });

        var telemetry = builder.Services.AddOpenTelemetry();
        telemetry.ConfigureResource(resource => resource.AddService(ServiceName, serviceNamespace: "northwind", serviceVersion: build.Version));
        telemetry.WithTracing(tracing => tracing.AddSource(OrderOpsTelemetry.Name));
        telemetry.WithMetrics(metrics => metrics.AddMeter(OrderOpsTelemetry.Name));

        if (settings.UseAzureMonitor)
        {
            telemetry.UseAzureMonitor(options => options.ConnectionString = settings.ApplicationInsightsConnectionString);
        }
        else
        {
            telemetry.WithTracing(tracing => tracing.AddAspNetCoreInstrumentation().AddHttpClientInstrumentation());
            telemetry.WithMetrics(metrics => metrics.AddAspNetCoreInstrumentation().AddHttpClientInstrumentation().AddRuntimeInstrumentation());
        }

        if (builder.Configuration.GetValue<bool>("Telemetry:ConsoleExporter"))
        {
            telemetry.WithTracing(tracing => tracing.AddConsoleExporter());
            telemetry.WithMetrics(metrics => metrics.AddConsoleExporter());
        }

        return builder;
    }
}
