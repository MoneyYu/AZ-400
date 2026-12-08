using System.Text.Json;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Northwind.OrderOps.Web.Configuration;
using Northwind.OrderOps.Web.Domain;
using Northwind.OrderOps.Web.Services;

namespace Northwind.OrderOps.Web.Health;

/// <summary>
/// Readiness: can the app reach its data? Services are resolved inside the check, so a bad storage setting turns
/// <c>/health/ready</c> into 503 while <c>/health/live</c> keeps answering 200.
/// </summary>
public sealed class StorageHealthCheck(IServiceProvider services, OrderOpsSettings settings) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        if (settings.ConfigurationProblem is { } problem)
        {
            return HealthCheckResult.Unhealthy(problem);
        }

        try
        {
            var probe = services.GetRequiredService<IStorageProbe>();
            var check = await probe.CheckAsync(cancellationToken);
            var data = new Dictionary<string, object> { ["kind"] = probe.Kind, ["target"] = probe.Description };

            return check.IsHealthy
                ? HealthCheckResult.Healthy(check.Message, data)
                : HealthCheckResult.Unhealthy(check.Message, data: data);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return HealthCheckResult.Unhealthy($"Storage is not usable ({ex.GetType().Name}). Check the OrderOps:Storage settings.");
        }
    }
}

/// <summary>An empty catalog is reported as degraded (the app still answers); an unreadable one as unhealthy.</summary>
public sealed class CatalogHealthCheck(IServiceProvider services) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            var items = await services.GetRequiredService<CatalogService>().ListAsync(cancellationToken);
            var data = new Dictionary<string, object> { ["items"] = items.Count };

            return items.Count == 0
                ? HealthCheckResult.Degraded("The catalog is empty.", data: data)
                : HealthCheckResult.Healthy($"{items.Count} catalog items.", data);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return HealthCheckResult.Unhealthy($"The catalog could not be read ({ex.GetType().Name}).");
        }
    }
}

public static class HealthResponses
{
    public const string ReadyTag = "ready";

    public static Task WriteAsync(HttpContext context, HealthReport report)
    {
        var build = context.RequestServices.GetRequiredService<BuildInfo>();

        context.Response.ContentType = "application/json; charset=utf-8";
        context.Response.Headers.CacheControl = "no-store";

        var payload = new
        {
            status = report.Status.ToString(),
            version = build.Version,
            gitSha = build.GitShaShort,
            slot = build.Slot,
            checks = report.Entries.Select(entry => new
            {
                name = entry.Key,
                status = entry.Value.Status.ToString(),
                description = entry.Value.Description,
                data = entry.Value.Data,
            }),
        };

        return JsonSerializer.SerializeAsync(context.Response.Body, payload, OrderOpsJson.Options, context.RequestAborted);
    }

    public static HealthCheckOptions Live() => new()
    {
        Predicate = _ => false,
        ResponseWriter = WriteAsync,
    };

    public static HealthCheckOptions Ready() => new()
    {
        Predicate = registration => registration.Tags.Contains(ReadyTag),
        ResponseWriter = WriteAsync,
    };
}
