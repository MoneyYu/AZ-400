using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace Contoso.eShop.IntegrationTests;

internal sealed class EshopTestScope : IDisposable
{
    private static readonly string EshopRoot = FindEshopRoot();
    private readonly Dictionary<string, string?> _settings = new();

    public static string Root => EshopRoot;
    public string StateDirectory { get; } = Path.Combine(EshopRoot, ".test-state", Guid.NewGuid().ToString("N"));

    public EshopTestScope Configure(string key, string? value)
    {
        _settings[key] = value;
        return this;
    }

    public WebApplicationFactory<TProgram> CreateApp<TProgram>() where TProgram : class =>
        new WebApplicationFactory<TProgram>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("EShop:DataPath", EshopRoot);
            builder.UseSetting("EShop:StateDataPath", StateDirectory);
            builder.UseSetting("EShop:Storage:ConnectionString", "");
            builder.UseSetting("APPLICATIONINSIGHTS_CONNECTION_STRING", "");
            foreach (var (key, value) in _settings)
            {
                if (value is not null)
                {
                    builder.UseSetting(key, value);
                }
            }

            builder.ConfigureAppConfiguration((_, configuration) =>
            {
                var settings = new Dictionary<string, string?>
                {
                    ["EShop:DataPath"] = EshopRoot,
                    ["EShop:StateDataPath"] = StateDirectory,
                    ["EShop:Storage:ConnectionString"] = "",
                    ["Diagnostics:EnableSimulation"] = "false",
                    ["APPLICATIONINSIGHTS_CONNECTION_STRING"] = "",
                };
                foreach (var (key, value) in _settings)
                {
                    settings[key] = value;
                }

                configuration.AddInMemoryCollection(settings);
            });
        });

    public void Dispose()
    {
        if (Directory.Exists(StateDirectory))
        {
            Directory.Delete(StateDirectory, recursive: true);
        }
        else if (File.Exists(StateDirectory))
        {
            File.Delete(StateDirectory);
        }
    }

    private static string FindEshopRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Contoso.eShop.sln")) &&
                File.Exists(Path.Combine(directory.FullName, "sample-data", "catalog.json")))
            {
                return directory.FullName;
            }
        }

        throw new DirectoryNotFoundException("Could not locate the eShop sample data.");
    }
}
