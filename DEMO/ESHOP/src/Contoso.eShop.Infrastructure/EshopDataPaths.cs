using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Contoso.eShop.Infrastructure;

public sealed record EshopDataPaths(string SeedDirectory, string StateDataPath)
{
    public static EshopDataPaths FromConfiguration(IConfiguration configuration, IHostEnvironment environment, string? outputDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);
        var contentRoot = Path.GetFullPath(environment.ContentRootPath);
        var configuredRoot = configuration["EShop:DataPath"];
        var dataRoot = string.IsNullOrWhiteSpace(configuredRoot)
            ? contentRoot
            : Path.GetFullPath(configuredRoot, contentRoot);
        var configuredState = configuration["EShop:StateDataPath"];
        var statePath = string.IsNullOrWhiteSpace(configuredState)
            ? Path.Combine(dataRoot, "App_Data")
            : Path.GetFullPath(configuredState, contentRoot);
        return new EshopDataPaths(
            SampleDataLocator.Find(configuredRoot, contentRoot, outputDirectory),
            statePath);
    }
}
