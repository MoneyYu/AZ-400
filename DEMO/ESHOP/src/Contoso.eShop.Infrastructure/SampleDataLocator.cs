namespace Contoso.eShop.Infrastructure;

public static class SampleDataLocator
{
    public static string Find(string? dataRoot, string contentRootPath, string? outputDirectory = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contentRootPath);
        var contentRoot = Path.GetFullPath(contentRootPath);

        if (!string.IsNullOrWhiteSpace(dataRoot))
        {
            var configuredRoot = Path.GetFullPath(dataRoot, contentRoot);
            return RequireSampleData(Path.Combine(configuredRoot, "sample-data"));
        }

        foreach (var root in new[] { contentRoot, outputDirectory ?? AppContext.BaseDirectory })
        {
            var candidate = Path.GetFullPath(Path.Combine(root, "sample-data"));
            if (HasSeedFiles(candidate))
            {
                return candidate;
            }
        }

        throw new DirectoryNotFoundException("Could not find sample-data containing catalog.json, orders.json, and reviews.json.");
    }

    private static string RequireSampleData(string path)
    {
        var fullPath = Path.GetFullPath(path);
        return HasSeedFiles(fullPath)
            ? fullPath
            : throw new DirectoryNotFoundException($"The configured data root does not contain the required sample-data files: {fullPath}");
    }

    private static bool HasSeedFiles(string path) =>
        File.Exists(Path.Combine(path, "catalog.json")) &&
        File.Exists(Path.Combine(path, "orders.json")) &&
        File.Exists(Path.Combine(path, "reviews.json"));
}
