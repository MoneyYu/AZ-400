using Microsoft.Extensions.Options;
using Northwind.OrderOps.Web.Configuration;

namespace Northwind.OrderOps.Web.Services;

/// <summary>
/// Finds the folder with <c>seed-catalog.json</c>, <c>seed-orders.json</c> and <c>attachments\</c>.
/// </summary>
/// <remarks>
/// Search order: <c>OrderOps:SampleDataPath</c>, <c>sample-data</c> next to the binaries (the build copies it there),
/// <c>sample-data</c> under the content root, then each parent folder of the binaries (a source checkout).
/// </remarks>
public sealed class SampleDataLocator
{
    public const string SeedCatalogFile = "seed-catalog.json";
    public const string SeedOrdersFile = "seed-orders.json";

    private readonly Lazy<string?> _directory;

    public SampleDataLocator(IOptionsMonitor<OrderOpsOptions> options, IHostEnvironment environment)
    {
        _directory = new Lazy<string?>(() => Locate(options.CurrentValue.SampleDataPath, AppContext.BaseDirectory, environment.ContentRootPath));
    }

    public string? Directory => _directory.Value;

    public string? CatalogPath => Directory is null ? null : Path.Combine(Directory, SeedCatalogFile);

    public string? OrdersPath => Directory is null ? null : Path.Combine(Directory, SeedOrdersFile);

    public string? AttachmentsDirectory => Directory is null ? null : Path.Combine(Directory, "attachments");

    public static string? Locate(string? configuredPath, string baseDirectory, string contentRoot)
    {
        foreach (var candidate in Candidates(configuredPath, baseDirectory, contentRoot))
        {
            if (File.Exists(Path.Combine(candidate, SeedCatalogFile)) || File.Exists(Path.Combine(candidate, SeedOrdersFile)))
            {
                return Path.GetFullPath(candidate);
            }
        }

        return null;
    }

    private static IEnumerable<string> Candidates(string? configuredPath, string baseDirectory, string contentRoot)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            yield return Path.IsPathRooted(configuredPath) ? configuredPath : Path.Combine(contentRoot, configuredPath);
        }

        yield return Path.Combine(baseDirectory, "sample-data");
        yield return Path.Combine(contentRoot, "sample-data");

        var current = new DirectoryInfo(baseDirectory);
        for (var depth = 0; depth < 6 && current is not null; depth++, current = current.Parent)
        {
            yield return Path.Combine(current.FullName, "sample-data");
        }
    }
}
