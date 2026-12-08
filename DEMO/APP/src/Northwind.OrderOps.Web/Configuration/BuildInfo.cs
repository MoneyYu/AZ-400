using System.Reflection;
using Northwind.Pricing;

namespace Northwind.OrderOps.Web.Configuration;

/// <summary>What this running instance is: version, commit, slot and which Pricing build it loaded.</summary>
/// <param name="Version">SemVer without build metadata, e.g. <c>1.1.0</c> (what the deploy scripts compare).</param>
/// <param name="InformationalVersion">Full version including <c>+sha</c>.</param>
/// <param name="GitSha">Full commit SHA, or <c>unknown</c>.</param>
/// <param name="Slot">App Service slot role: production, staging, canary, or local.</param>
/// <param name="Environment">ASP.NET Core environment name.</param>
/// <param name="DemoLabel">Free-form label from <c>Demo:Version</c>; display only.</param>
/// <param name="PricingVersion">Version of the loaded Northwind.Pricing assembly.</param>
/// <param name="PricingSource">Project reference or NuGet package.</param>
public sealed record BuildInfo(
    string Version,
    string InformationalVersion,
    string GitSha,
    string Slot,
    string Environment,
    string? DemoLabel,
    string PricingVersion,
    string PricingSource)
{
    public const string Unknown = "unknown";

    public string GitShaShort => GitSha.Length > 7 ? GitSha[..7] : GitSha;

    public static BuildInfo Create(IConfiguration configuration, string environmentName, Assembly? assembly = null)
    {
        assembly ??= typeof(BuildInfo).Assembly;

        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString(3)
            ?? "0.0.0";
        var plus = informational.IndexOf('+');
        var version = plus >= 0 ? informational[..plus] : informational;
        var stamped = plus >= 0 ? informational[(plus + 1)..] : null;

        var sha = FirstKnown(
            stamped,
            configuration["App:CommitSha"],
            configuration["GITHUB_SHA"],
            configuration["BUILD_SOURCEVERSION"]) ?? Unknown;

        var slot = FirstKnown(configuration["App:SlotRole"], configuration["WEBSITE_SLOT_NAME"]) ?? "local";

        var pricingSource = assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute => attribute.Key == "PricingSource")?.Value ?? "Project reference";

        return new BuildInfo(
            version,
            informational,
            sha,
            slot.ToLowerInvariant(),
            environmentName,
            string.IsNullOrWhiteSpace(configuration["Demo:Version"]) ? null : configuration["Demo:Version"],
            PricingInfo.Version,
            pricingSource);
    }

    private static string? FirstKnown(params string?[] values) =>
        values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value) && !string.Equals(value, Unknown, StringComparison.OrdinalIgnoreCase))?.Trim();
}
