using Northwind.Pricing;

namespace Northwind.OrderOps.Web.Configuration;

/// <summary>Settings bound from the <c>OrderOps</c> section. They can change while the app runs (App Configuration refresh).</summary>
public sealed class OrderOpsOptions
{
    public const string SectionName = "OrderOps";

    /// <summary>Folder with <c>seed-catalog.json</c>, <c>seed-orders.json</c> and <c>attachments\</c>. Empty means auto-detect.</summary>
    public string? SampleDataPath { get; set; }

    /// <summary>Writable folder for local orders and uploads. Empty means <c>App_Data</c> under the content root.</summary>
    public string? DataPath { get; set; }

    public long MaxUploadBytes { get; set; } = 5 * 1024 * 1024;

    /// <summary>Upper limit for the bulk discount while the <c>BulkDiscountCalculator</c> flag is on.</summary>
    public decimal MaxBulkDiscountPercent { get; set; } = BulkDiscountCalculator.DefaultMaxPercent;

    public string DefaultTaxRegion { get; set; } = "US-TX";

    /// <summary>A line of text shown on every page; the lab changes it in App Configuration to show live refresh.</summary>
    public string? SiteBanner { get; set; }

    /// <summary>Resolved value of the Key Vault reference <c>OrderOps:DemoSecret</c>. Only a fingerprint is ever shown.</summary>
    public string? DemoSecret { get; set; }

    public KeyVaultOptions KeyVault { get; set; } = new();
}

public sealed class KeyVaultOptions
{
    /// <summary>Vault address such as <c>https://kv-name.vault.azure.net/</c>; enables the live secret lookup.</summary>
    public string? VaultUri { get; set; }

    public string SecretName { get; set; } = "OrderOps-DemoSecret";

    /// <summary>Full secret URI as used by an App Service Key Vault reference (optional, shows the pinned version).</summary>
    public string? SecretUri { get; set; }

    /// <summary>Resolved value of the Key Vault reference <c>OrderOps:KeyVault:DemoSecret</c>.</summary>
    public string? DemoSecret { get; set; }

    /// <summary>Version label shown when no vault is configured (local mode).</summary>
    public string PlaceholderVersion { get; set; } = "local-placeholder-v1";

    public int LookupCacheSeconds { get; set; } = 5;
}

/// <summary>Settings for <c>POST /api/diagnostics/simulate</c> (section <c>Diagnostics</c>).</summary>
public sealed class DiagnosticsOptions
{
    public const string SectionName = "Diagnostics";

    /// <summary>Turns the simulation endpoint on. <c>EnableSimulation</c> is accepted as a synonym.</summary>
    public bool Enabled { get; set; }

    public bool EnableSimulation { get; set; }

    public int MaxDelayMs { get; set; } = 5000;

    public bool IsEnabled => Enabled || EnableSimulation;
}
