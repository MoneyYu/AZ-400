using System.Diagnostics.Metrics;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Northwind.OrderOps.Tests;
using Northwind.OrderOps.Web.Features;
using Northwind.OrderOps.Web.Telemetry;

namespace Northwind.OrderOps.IntegrationTests.Support;

internal sealed record FactoryOptions
{
    public string Environment { get; init; } = "Development";

    /// <summary>The feature flags to run with. <c>null</c> keeps <c>featureflags.local.json</c> as it ships.</summary>
    public TestFlags? Flags { get; init; } = new();

    public string? CatalogJson { get; init; } = Fixtures.CatalogJson;

    public string? OrdersJson { get; init; } = Fixtures.OrdersJson;

    /// <summary>Reads the <c>sample-data</c> folder of the repository instead of the fixtures.</summary>
    public bool RealSampleData { get; init; }

    public IReadOnlyDictionary<string, string?> Settings { get; init; } = new Dictionary<string, string?>();

    /// <summary>The clock of the app. It stands still, so order ids, dates and stored file names are known in advance.</summary>
    public DateTimeOffset Now { get; init; } = new(2026, 3, 5, 10, 0, 0, TimeSpan.Zero);
}

internal sealed class FixedClock(DateTimeOffset now) : TimeProvider
{
    private DateTimeOffset _now = now;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan duration) => _now += duration;
}

/// <summary>
/// The whole app, started in memory. Each factory has its own scratch folder (sample data and <c>App_Data</c>) under the
/// test output folder, so a test never touches the repository and never sees another test's orders.
/// </summary>
public sealed class OrderOpsFactory : WebApplicationFactory<Program>
{
    private readonly FactoryOptions _options;
    private readonly string _root = Path.Combine(AppContext.BaseDirectory, "scratch", "it-" + Guid.NewGuid().ToString("N"));

    static OrderOpsFactory()
    {
        // A developer machine may export these; a test run must neither send telemetry nor switch to Azure.
        foreach (var name in new[] { "APPLICATIONINSIGHTS_CONNECTION_STRING", "AZURE_STORAGE_CONNECTION_STRING", "AZURE_APPCONFIGURATION_CONNECTION_STRING" })
        {
            Environment.SetEnvironmentVariable(name, null);
        }
    }

    /// <summary>The app as a developer runs it: Development, shipped flags are replaced by <see cref="TestFlags"/> defaults.</summary>
    public OrderOpsFactory()
        : this(new FactoryOptions())
    {
    }

    internal OrderOpsFactory(FactoryOptions options)
    {
        _options = options;
        WriteSampleData();
    }

    public string DataFolder => Path.Combine(_root, "App_Data");

    public string SampleDataFolder => _options.RealSampleData ? RepoPaths.SampleData : Path.Combine(_root, "sample-data");

    public HttpClient CreateAppClient(string? persona = null, bool followRedirects = false)
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = followRedirects });
        if (persona is not null)
        {
            client.DefaultRequestHeaders.Add(DemoPersonas.HeaderName, persona);
        }

        return client;
    }

    public T Service<T>()
        where T : notnull =>
        Services.GetRequiredService<T>();

    public MetricCollector<T> Collect<T>(string instrument)
        where T : struct
    {
        // The instruments are created with the first OrderOpsMetrics; create it before listening so no measurement is missed.
        Services.GetRequiredService<OrderOpsMetrics>();
        return new MetricCollector<T>(Services.GetRequiredService<IMeterFactory>(), OrderOpsTelemetry.Name, instrument);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(_options.Environment);
        builder.ConfigureTestServices(services => services.AddSingleton<TimeProvider>(new FixedClock(_options.Now)));
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            if (_options.Flags is { } flags)
            {
                // Flags from two sources would be merged by array index, so the shipped file is replaced rather than added to.
                foreach (var source in configuration.Sources.OfType<JsonConfigurationSource>().Where(source => source.Path == "featureflags.local.json").ToList())
                {
                    configuration.Sources.Remove(source);
                }

                configuration.AddInMemoryCollection(flags.ToConfiguration());
            }

            var settings = new Dictionary<string, string?>
            {
                ["OrderOps:DataPath"] = DataFolder,
                ["OrderOps:SampleDataPath"] = SampleDataFolder,
            };
            foreach (var (key, value) in _options.Settings)
            {
                settings[key] = value;
            }

            configuration.AddInMemoryCollection(settings);
        });

        // Program.cs reads a few settings (the Data Protection storage) while it builds the host, before ConfigureAppConfiguration
        // callbacks run; host settings are visible by then, as environment variables and appsettings.json are in a deployment.
        foreach (var (key, value) in _options.Settings)
        {
            builder.UseSetting(key, value);
        }
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        if (disposing)
        {
            try
            {
                Directory.Delete(_root, recursive: true);
            }
            catch (IOException)
            {
                // A leftover scratch folder is harmless: it lives under bin\.
            }
        }
    }

    private void WriteSampleData()
    {
        if (_options.RealSampleData)
        {
            return;
        }

        var folder = Directory.CreateDirectory(SampleDataFolder).FullName;
        if (_options.CatalogJson is { } catalog)
        {
            File.WriteAllText(Path.Combine(folder, "seed-catalog.json"), catalog);
        }

        if (_options.OrdersJson is { } orders)
        {
            File.WriteAllText(Path.Combine(folder, "seed-orders.json"), orders);
        }

        var attachments = Directory.CreateDirectory(Path.Combine(folder, "attachments")).FullName;
        File.WriteAllBytes(Path.Combine(attachments, Fixtures.SampleAttachmentName), Fixtures.Pdf("sample invoice"));
    }
}

internal static class RepoPaths
{
    public static string AppRoot { get; } = FindAppRoot();

    public static string SampleData => Path.Combine(AppRoot, "sample-data");

    public static string WebProject => Path.Combine(AppRoot, "src", "Northwind.OrderOps.Web");

    private static string FindAppRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Northwind.OrderOps.sln")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("Northwind.OrderOps.sln was not found above the test output folder; run the tests from a checkout of the repository.");
    }
}
