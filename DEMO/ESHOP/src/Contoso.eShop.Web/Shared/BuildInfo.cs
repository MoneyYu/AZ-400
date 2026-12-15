using System.Reflection;
using Contoso.eShop.Core;

namespace Contoso.eShop.Hosting;

public sealed record BuildInfo(
    string Version,
    string InformationalVersion,
    string GitSha,
    string SlotRole,
    string PricingSource,
    string PricingVersion)
{
    public static BuildInfo Create(IConfiguration configuration, Assembly assembly)
    {
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString(3) ?? "0.0.0";
        var plus = informational.IndexOf('+');
        var version = plus < 0 ? informational : informational[..plus];
        var stampedSha = plus < 0 ? null : informational[(plus + 1)..];
        var sha = FirstKnown(stampedSha, configuration["App:CommitSha"], configuration["GITHUB_SHA"],
            configuration["BUILD_SOURCEVERSION"]) ?? "unknown";
        var slot = FirstKnown(configuration["App:SlotRole"], configuration["WEBSITE_SLOT_NAME"]) ?? "local";
        var source = assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute => attribute.Key == "PricingSource")?.Value ?? "Project reference";
        var pricingVersion = typeof(PricingRules).Assembly.GetName().Version?.ToString(3) ?? "unknown";
        return new BuildInfo(version, informational, sha, slot.ToLowerInvariant(), source, pricingVersion);
    }

    private static string? FirstKnown(params string?[] values) =>
        values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value) &&
            !string.Equals(value, "unknown", StringComparison.OrdinalIgnoreCase))?.Trim();
}
