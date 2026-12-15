using System.Globalization;
using Contoso.eShop.Core;

namespace Contoso.eShop.Infrastructure;

internal static class OrderIds
{
    private const string Prefix = "ORD-ESH-";

    public static string Next(DateOnly date, IEnumerable<Order> orders)
    {
        var max = 0;
        foreach (var order in orders)
        {
            if (TryGetSequence(order.Id, out var sequence))
            {
                max = Math.Max(max, sequence);
            }
        }

        if (max >= 9999)
        {
            throw new InvalidOperationException("All four-digit eShop order sequences have been used.");
        }

        return $"{Prefix}{date.Year:D4}-{(max + 1).ToString("D4", CultureInfo.InvariantCulture)}";
    }

    public static bool TryGetSequence(string id, out int sequence)
    {
        sequence = 0;
        return id.Length == 17 && id.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) &&
            id[12] == '-' &&
            int.TryParse(id.AsSpan(8, 4), NumberStyles.None, CultureInfo.InvariantCulture, out _) &&
            int.TryParse(id.AsSpan(13, 4), NumberStyles.None, CultureInfo.InvariantCulture, out sequence);
    }
}
