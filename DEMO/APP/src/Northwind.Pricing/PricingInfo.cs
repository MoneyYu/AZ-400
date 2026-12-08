using System.Reflection;

namespace Northwind.Pricing;

/// <summary>Tells the host which build of Northwind.Pricing is loaded (project reference or NuGet package).</summary>
public static class PricingInfo
{
    /// <summary>The NuGet package id.</summary>
    public const string PackageId = "Northwind.Pricing";

    /// <summary>The loaded assembly's version, read from its informational version.</summary>
    public static PricingVersion Current { get; } = ReadCurrent();

    /// <summary>The SemVer without build metadata, for example <c>1.1.0-beta.1</c>.</summary>
    public static string Version => Current.Version;

    /// <summary>The full informational version including build metadata, for example <c>1.1.0+abc1234</c>.</summary>
    public static string InformationalVersion => Current.ToString();

    /// <summary>The commit SHA stamped at build time, or <see langword="null"/> when none was stamped.</summary>
    public static string? SourceRevision => Current.BuildMetadata;

    /// <summary><see langword="true"/> for a pre-release build such as <c>1.1.0-beta.1</c>.</summary>
    public static bool IsPrerelease => Current.IsPrerelease;

    private static PricingVersion ReadCurrent()
    {
        var assembly = typeof(PricingInfo).Assembly;
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (PricingVersion.TryParse(informational, out var parsed) && parsed is not null)
        {
            return parsed;
        }

        var fallback = assembly.GetName().Version;
        return fallback is null ? new PricingVersion(0, 0, 0) : new PricingVersion(fallback.Major, fallback.Minor, Math.Max(fallback.Build, 0));
    }
}
