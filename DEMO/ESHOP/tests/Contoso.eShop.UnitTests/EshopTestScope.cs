namespace Contoso.eShop.UnitTests;

internal sealed class EshopTestScope : IDisposable
{
    public static string EshopRoot { get; } = FindEshopRoot();

    public static string SeedDirectory => Path.Combine(EshopRoot, "sample-data");

    public string StateDirectory { get; } = Path.Combine(EshopRoot, ".test-state", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(StateDirectory))
        {
            Directory.Delete(StateDirectory, recursive: true);
        }
    }

    private static string FindEshopRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "sample-data", "catalog.json")) &&
                File.Exists(Path.Combine(directory.FullName, "Contoso.eShop.sln")))
            {
                return directory.FullName;
            }
        }

        throw new DirectoryNotFoundException("Could not locate the eShop sample-data directory.");
    }
}
