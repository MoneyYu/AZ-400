using Azure.Identity;
using Microsoft.Extensions.Configuration.AzureAppConfiguration;
using Northwind.OrderOps.Web.Configuration;

namespace Northwind.OrderOps.Web.Hosting;

public static class OrderOpsConfigurationExtensions
{
    public const string LocalFeatureFlagsFile = "featureflags.local.json";

    /// <summary>
    /// Adds the configuration sources that depend on the settings read so far: Azure App Configuration (settings and
    /// feature flags) when a connection string or endpoint is present, otherwise the local feature flag file.
    /// </summary>
    /// <returns>The settings as they were when the sources were chosen.</returns>
    public static OrderOpsSettings AddOrderOpsConfiguration(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var settings = OrderOpsSettings.From(builder.Configuration);

        if (settings.UseAppConfiguration)
        {
            builder.Configuration.AddAzureAppConfiguration(options => Configure(options, settings), optional: true);
            builder.Services.AddAzureAppConfiguration();
        }
        else
        {
            // Flags from two sources would be merged by array index, so the file is only read when App Configuration is not used.
            builder.Configuration.AddJsonFile(LocalFeatureFlagsFile, optional: true, reloadOnChange: true);
        }

        return settings;
    }

    private static void Configure(AzureAppConfigurationOptions options, OrderOpsSettings settings)
    {
        if (!string.IsNullOrWhiteSpace(settings.AppConfigConnectionString))
        {
            options.Connect(settings.AppConfigConnectionString);
        }
        else
        {
            options.Connect(new Uri(settings.AppConfigEndpoint!), new DefaultAzureCredential());
        }

        // Short intervals keep the classroom demo lively: change a value or flag, refresh the page a few seconds later.
        options
            .Select("OrderOps:*")
            .ConfigureRefresh(refresh => refresh.RegisterAll().SetRefreshInterval(TimeSpan.FromSeconds(5)))
            .UseFeatureFlags(flags => flags.SetRefreshInterval(TimeSpan.FromSeconds(5)))
            .ConfigureKeyVault(keyVault => keyVault.SetCredential(new DefaultAzureCredential()))
            .ConfigureStartupOptions(startup => startup.Timeout = TimeSpan.FromSeconds(15));
    }
}
