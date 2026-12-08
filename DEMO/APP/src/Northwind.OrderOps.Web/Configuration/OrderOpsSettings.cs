using Microsoft.Extensions.Configuration;

namespace Northwind.OrderOps.Web.Configuration;

public enum OrderOpsMode
{
    /// <summary>Use each Azure service whose connection setting is present, local files for the rest.</summary>
    Auto,

    /// <summary>Ignore every Azure setting. Nothing leaves the machine.</summary>
    Local,

    /// <summary>Storage must be Azure Blob and Table; a missing setting is reported by /health/ready.</summary>
    Azure,
}

/// <summary>
/// The settings that decide which services are wired at startup. <c>Program.cs</c> reads them at boot for what must exist
/// up front (the App Configuration source, the telemetry exporters and the shared Data Protection key ring); the
/// container reads them again from the final configuration when it first needs a repository.
/// </summary>
/// <remarks>
/// Connection strings carry account keys (allowed in this lab); they are never logged or shown.
/// </remarks>
public sealed record OrderOpsSettings
{
    public OrderOpsMode Mode { get; init; } = OrderOpsMode.Auto;

    public string? StorageConnectionString { get; init; }

    /// <summary>Storage account name for the optional managed-identity path (<c>DefaultAzureCredential</c>).</summary>
    public string? StorageAccountName { get; init; }

    public string? AppConfigConnectionString { get; init; }

    /// <summary>App Configuration endpoint for the optional managed-identity path.</summary>
    public string? AppConfigEndpoint { get; init; }

    public string? ApplicationInsightsConnectionString { get; init; }

    public string BlobContainer { get; init; } = "attachments";

    public string OrdersTable { get; init; } = "orders";

    public string ProductsTable { get; init; } = "products";

    public bool UseAzureStorage =>
        Mode != OrderOpsMode.Local && (!string.IsNullOrWhiteSpace(StorageConnectionString) || !string.IsNullOrWhiteSpace(StorageAccountName));

    public bool UseAppConfiguration =>
        Mode != OrderOpsMode.Local && (!string.IsNullOrWhiteSpace(AppConfigConnectionString) || !string.IsNullOrWhiteSpace(AppConfigEndpoint));

    public bool UseAzureMonitor =>
        Mode != OrderOpsMode.Local && !string.IsNullOrWhiteSpace(ApplicationInsightsConnectionString);

    /// <summary>Set when <c>OrderOps:Mode</c> is <c>Azure</c> but storage is not configured.</summary>
    public string? ConfigurationProblem =>
        Mode == OrderOpsMode.Azure && !UseAzureStorage
            ? "OrderOps:Mode is Azure but neither OrderOps:Storage:ConnectionString nor OrderOps:Storage:AccountName is set."
            : null;

    public static OrderOpsSettings From(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var mode = Enum.TryParse<OrderOpsMode>(configuration["OrderOps:Mode"], ignoreCase: true, out var parsed) ? parsed : OrderOpsMode.Auto;

        return new OrderOpsSettings
        {
            Mode = mode,
            StorageConnectionString = First(
                configuration,
                "OrderOps:Storage:ConnectionString",
                "ConnectionStrings:Storage",
                "Storage:ConnectionString",
                "AZURE_STORAGE_CONNECTION_STRING"),
            StorageAccountName = First(configuration, "OrderOps:Storage:AccountName"),
            AppConfigConnectionString = First(
                configuration,
                "OrderOps:AppConfiguration:ConnectionString",
                "ConnectionStrings:AppConfig",
                "AZURE_APPCONFIGURATION_CONNECTION_STRING"),
            AppConfigEndpoint = First(configuration, "OrderOps:AppConfiguration:Endpoint"),
            ApplicationInsightsConnectionString = First(
                configuration,
                "APPLICATIONINSIGHTS_CONNECTION_STRING",
                "OrderOps:ApplicationInsights:ConnectionString"),
            BlobContainer = First(configuration, "OrderOps:BlobContainer") ?? "attachments",
            OrdersTable = First(configuration, "OrderOps:OrdersTable") ?? "orders",
            ProductsTable = First(configuration, "OrderOps:ProductsTable") ?? "products",
        };
    }

    private static string? First(IConfiguration configuration, params string[] keys)
    {
        foreach (var key in keys)
        {
            var value = configuration[key];
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value.Trim();
            }
        }

        return null;
    }
}
