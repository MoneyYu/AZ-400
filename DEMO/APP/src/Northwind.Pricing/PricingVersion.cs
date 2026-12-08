using System.Text.RegularExpressions;

namespace Northwind.Pricing;

/// <summary>A Semantic Versioning 2.0 version such as <c>1.1.0</c>, <c>1.1.0-beta.1</c> or <c>1.1.0+abc1234</c>.</summary>
/// <param name="Major">Incompatible API changes.</param>
/// <param name="Minor">Backwards-compatible features.</param>
/// <param name="Patch">Backwards-compatible fixes.</param>
/// <param name="PreRelease">The part after <c>-</c>, or <see langword="null"/> for a release.</param>
/// <param name="BuildMetadata">The part after <c>+</c> (the commit SHA for builds stamped by CI), or <see langword="null"/>.</param>
public sealed partial record PricingVersion(int Major, int Minor, int Patch, string? PreRelease = null, string? BuildMetadata = null)
{
    /// <summary>The version without build metadata, for example <c>1.1.0-beta.1</c>.</summary>
    public string Version => PreRelease is null ? $"{Major}.{Minor}.{Patch}" : $"{Major}.{Minor}.{Patch}-{PreRelease}";

    /// <summary><see langword="true"/> when the version has a pre-release label.</summary>
    public bool IsPrerelease => PreRelease is not null;

    /// <summary>Parses SemVer 2.0 text.</summary>
    /// <param name="text">The text to parse.</param>
    /// <param name="version">The parsed version, or <see langword="null"/> when parsing fails.</param>
    /// <returns><see langword="true"/> when <paramref name="text"/> is valid SemVer 2.0.</returns>
    public static bool TryParse(string? text, out PricingVersion? version)
    {
        version = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var match = SemVerPattern().Match(text.Trim());
        if (!match.Success
            || !int.TryParse(match.Groups["major"].Value, out var major)
            || !int.TryParse(match.Groups["minor"].Value, out var minor)
            || !int.TryParse(match.Groups["patch"].Value, out var patch))
        {
            return false;
        }

        version = new PricingVersion(
            major,
            minor,
            patch,
            match.Groups["pre"].Success ? match.Groups["pre"].Value : null,
            match.Groups["build"].Success ? match.Groups["build"].Value : null);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => BuildMetadata is null ? Version : $"{Version}+{BuildMetadata}";

    [GeneratedRegex(
        @"^(?<major>0|[1-9]\d*)\.(?<minor>0|[1-9]\d*)\.(?<patch>0|[1-9]\d*)(?:-(?<pre>(?:0|[1-9]\d*|\d*[a-zA-Z-][0-9a-zA-Z-]*)(?:\.(?:0|[1-9]\d*|\d*[a-zA-Z-][0-9a-zA-Z-]*))*))?(?:\+(?<build>[0-9a-zA-Z-]+(?:\.[0-9a-zA-Z-]+)*))?$",
        RegexOptions.CultureInvariant)]
    private static partial Regex SemVerPattern();
}
