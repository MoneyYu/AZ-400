namespace Northwind.Pricing.Tests;

internal static class SeedData
{
    private static readonly Lazy<string?> Directory = new(Find);

    public static string? DirectoryPath => Directory.Value;

    public static string Path(string fileName) =>
        System.IO.Path.Combine(DirectoryPath ?? throw new InvalidOperationException("sample-data was not found."), fileName);

    private static string? Find()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        for (var depth = 0; depth < 10 && current is not null; depth++, current = current.Parent)
        {
            var candidate = System.IO.Path.Combine(current.FullName, "sample-data");
            if (File.Exists(System.IO.Path.Combine(candidate, "seed-orders.json")))
            {
                return candidate;
            }
        }

        return null;
    }
}

/// <summary>A fact that is skipped when the sample-data folder is not part of the checkout.</summary>
public sealed class SeedDataFactAttribute : FactAttribute
{
    public SeedDataFactAttribute()
    {
        if (SeedData.DirectoryPath is null)
        {
            Skip = "sample-data\\seed-orders.json was not found next to the sources.";
        }
    }
}
