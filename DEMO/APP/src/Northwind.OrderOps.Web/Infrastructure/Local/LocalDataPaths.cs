using Microsoft.Extensions.Options;
using Northwind.OrderOps.Web.Configuration;

namespace Northwind.OrderOps.Web.Infrastructure.Local;

/// <summary>The writable folders used in local mode: new orders, uploads and (optionally) Data Protection keys.</summary>
public sealed class LocalDataPaths
{
    public LocalDataPaths(IOptionsMonitor<OrderOpsOptions> options, IHostEnvironment environment, ILogger<LocalDataPaths> logger)
    {
        var configured = options.CurrentValue.DataPath;
        var preferred = string.IsNullOrWhiteSpace(configured)
            ? Path.Combine(environment.ContentRootPath, "App_Data")
            : Path.IsPathRooted(configured) ? configured : Path.Combine(environment.ContentRootPath, configured);

        Root = Path.GetFullPath(preferred);
        if (!IsWritable(Root))
        {
            // Run-From-Package and read-only images mount the app folder read-only; the temp folder keeps the demo usable.
            var fallback = Path.Combine(Path.GetTempPath(), "northwind-orderops", "App_Data");
            logger.LogWarning("{Root} is not writable; using {Fallback} for local orders and uploads.", Root, fallback);
            Root = fallback;
        }
    }

    public string Root { get; }

    public string Orders => Path.Combine(Root, "orders");

    public string Uploads => Path.Combine(Root, "uploads");

    public string Keys => Path.Combine(Root, "keys");

    public static bool IsWritable(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            var probe = Path.Combine(directory, $".probe-{Guid.NewGuid():N}");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
