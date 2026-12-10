using System.Text.RegularExpressions;

namespace Northwind.OrderOps.Web.Services;

/// <summary>Order ids look like <c>ORD-NW-2026-0112</c>: a fixed prefix, the year and a running number.</summary>
public static partial class OrderIds
{
    public const string Prefix = "ORD-NW-";

    /// <summary>Ids end up in file names and table keys, so only letters, digits and dashes are accepted.</summary>
    public static bool IsValid(string? id) =>
        !string.IsNullOrEmpty(id) && id.Length <= 64 && id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');

    public static string Format(int year, int sequence) => $"{Prefix}{year}-{sequence:D4}";

    /// <summary>The stored spelling of <paramref name="id"/>: ids are upper case, but table keys are case sensitive and people type URLs.</summary>
    public static string Canonical(string id) =>
        IdPattern().IsMatch(id) || SeedIdPattern().IsMatch(id) ? id.ToUpperInvariant() : id;

    /// <summary>The next free id for <paramref name="year"/>: one more than the highest running number already used that year.</summary>
    public static string Next(IEnumerable<string> existingIds, int year)
    {
        var highest = 0;
        foreach (var id in existingIds)
        {
            var match = IdPattern().Match(id);
            if (match.Success
                && int.Parse(match.Groups["year"].Value, System.Globalization.CultureInfo.InvariantCulture) == year
                && int.TryParse(match.Groups["seq"].Value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var sequence))
            {
                highest = Math.Max(highest, sequence);
            }
        }

        return Format(year, highest + 1);
    }

    [GeneratedRegex(@"^ORD-NW-(?<year>\d{4})-(?<seq>\d{1,9})$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex IdPattern();

    [GeneratedRegex(@"^ORD-NW-SEED-[0-9]{4}$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex SeedIdPattern();
}
