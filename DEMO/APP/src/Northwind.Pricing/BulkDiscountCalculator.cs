namespace Northwind.Pricing;

/// <summary>
/// Volume pricing: the larger a single order line, the bigger the discount on that line.
/// </summary>
/// <remarks>
/// The Web application only applies this calculator while the <c>BulkDiscountCalculator</c> feature flag is on,
/// so the same order produces a different total before and after the flag is switched.
/// </remarks>
public sealed class BulkDiscountCalculator
{
    /// <summary>The highest discount percentage allowed when no other cap is supplied.</summary>
    public const decimal DefaultMaxPercent = 15m;

    // M07 teaching hook: change a tier here, raise the package version (1.1.0-beta.1) and pack again.
    private static readonly BulkDiscountTier[] DefaultTierTable =
    [
        new(10, 3m),
        new(25, 6m),
        new(50, 10m),
        new(100, 15m),
    ];

    private readonly BulkDiscountTier[] _tiers;

    /// <summary>Creates a calculator.</summary>
    /// <param name="tiers">Quantity tiers, or <see langword="null"/> for <see cref="DefaultTiers"/>.</param>
    /// <param name="maxPercent">Upper limit applied after the tier lookup, between 0 and 100.</param>
    /// <exception cref="ArgumentException">A tier has a quantity below 1, a percentage outside 0-100, or a duplicate quantity.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxPercent"/> is outside 0-100.</exception>
    public BulkDiscountCalculator(IEnumerable<BulkDiscountTier>? tiers = null, decimal maxPercent = DefaultMaxPercent)
    {
        if (maxPercent is < 0m or > 100m)
        {
            throw new ArgumentOutOfRangeException(nameof(maxPercent), maxPercent, "The maximum discount must be between 0 and 100 percent.");
        }

        var ordered = (tiers ?? DefaultTierTable).OrderBy(tier => tier.MinQuantity).ToArray();
        for (var i = 0; i < ordered.Length; i++)
        {
            var tier = ordered[i];
            if (tier.MinQuantity < 1)
            {
                throw new ArgumentException($"Tier quantity {tier.MinQuantity} must be at least 1.", nameof(tiers));
            }

            if (tier.Percent is < 0m or > 100m)
            {
                throw new ArgumentException($"Tier percentage {tier.Percent} must be between 0 and 100.", nameof(tiers));
            }

            if (i > 0 && ordered[i - 1].MinQuantity == tier.MinQuantity)
            {
                throw new ArgumentException($"Quantity {tier.MinQuantity} appears in more than one tier.", nameof(tiers));
            }
        }

        _tiers = ordered;
        MaxPercent = maxPercent;
    }

    /// <summary>The tiers of the built-in rule set: 10+ units 3%, 25+ 6%, 50+ 10%, 100+ 15%.</summary>
    public static IReadOnlyList<BulkDiscountTier> DefaultTiers => DefaultTierTable;

    /// <summary>A calculator with <see cref="DefaultTiers"/> and <see cref="DefaultMaxPercent"/>.</summary>
    public static BulkDiscountCalculator Default { get; } = new();

    /// <summary>The tiers in ascending quantity order.</summary>
    public IReadOnlyList<BulkDiscountTier> Tiers => _tiers;

    /// <summary>The cap applied to every discount.</summary>
    public decimal MaxPercent { get; }

    /// <summary>Returns the discount percentage earned by one line of <paramref name="quantity"/> units.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="quantity"/> is below 1.</exception>
    public decimal GetDiscountPercent(int quantity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(quantity, 1);

        var percent = 0m;
        foreach (var tier in _tiers)
        {
            if (quantity < tier.MinQuantity)
            {
                break;
            }

            percent = Math.Max(percent, tier.Percent);
        }

        return Math.Min(percent, MaxPercent);
    }

    /// <summary>Returns the discount amount, in cents precision, for one line.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="quantity"/> is below 1 or <paramref name="unitPrice"/> is negative.</exception>
    public decimal GetDiscountAmount(int quantity, decimal unitPrice)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(unitPrice);

        var gross = Money.Round(unitPrice * quantity);
        return Money.Round(gross * GetDiscountPercent(quantity) / 100m);
    }
}
