using System.Text.RegularExpressions;

namespace Northwind.OrderOps.Web.Services;

/// <summary>What an upload may look like, and how stored names are made safe.</summary>
public static partial class AttachmentRules
{
    private static readonly Dictionary<string, string> ContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = "application/pdf",
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
    };

    public static string AllowedExtensionsText => string.Join(", ", ContentTypes.Keys);

    public static bool TryGetContentType(string fileName, out string contentType)
    {
        var extension = Path.GetExtension(fileName);
        if (!string.IsNullOrEmpty(extension) && ContentTypes.TryGetValue(extension, out var found))
        {
            contentType = found;
            return true;
        }

        contentType = "application/octet-stream";
        return false;
    }

    /// <summary>A name that cannot escape the storage folder or container.</summary>
    public static bool IsSafeName(string? name) =>
        !string.IsNullOrEmpty(name) && SafeNamePattern().IsMatch(name) && !name.Contains("..", StringComparison.Ordinal);

    /// <summary>Checks the leading bytes against the claimed type, so a renamed .exe or .html is refused.</summary>
    public static bool HasExpectedSignature(string contentType, ReadOnlySpan<byte> head) => contentType switch
    {
        "application/pdf" => head.StartsWith("%PDF-"u8),
        "image/png" => head.StartsWith(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }),
        "image/jpeg" => head.StartsWith(new byte[] { 0xFF, 0xD8, 0xFF }),
        _ => false,
    };

    /// <summary>Builds a unique, URL-safe stored name such as <c>20260512T101500Z-3f9a1c2d-invoice.pdf</c>.</summary>
    public static string CreateStoredName(string originalFileName, DateTimeOffset now, Guid unique)
    {
        var extension = Path.GetExtension(originalFileName).ToLowerInvariant();
        var stem = Path.GetFileNameWithoutExtension(originalFileName);
        var cleaned = DotRuns().Replace(UnsafeCharacters().Replace(stem, "-"), ".").Trim('-', '.', '_');
        if (cleaned.Length > 60)
        {
            cleaned = cleaned[..60];
        }

        if (cleaned.Length == 0)
        {
            cleaned = "file";
        }

        return $"{now.UtcDateTime:yyyyMMdd'T'HHmmss'Z'}-{unique.ToString("N")[..8]}-{cleaned}{extension}";
    }

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,127}$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeNamePattern();

    [GeneratedRegex(@"[^A-Za-z0-9._-]+", RegexOptions.CultureInvariant)]
    private static partial Regex UnsafeCharacters();

    // IsSafeName refuses "..", so a name such as report..final.pdf must not be stored as it is.
    [GeneratedRegex(@"\.{2,}", RegexOptions.CultureInvariant)]
    private static partial Regex DotRuns();
}
