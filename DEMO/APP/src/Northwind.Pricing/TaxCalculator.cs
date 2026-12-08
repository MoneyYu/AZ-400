namespace Northwind.Pricing;

/// <summary>
/// Sales tax by region. Rates are illustrative classroom values, not tax advice.
/// </summary>
/// <remarks>
/// A region is an ISO country code with an optional subdivision, for example <c>US-TX</c> or <c>GB</c>.
/// Lookup order: the exact region, then the country part, then <see cref="DefaultRate"/>.
/// </remarks>
public sealed class TaxCalculator
{
    /// <summary>The Texas combined rate (8.25%) used by the seed orders and for unknown regions.</summary>
    public const decimal DefaultRate = 0.0825m;

    private static readonly Dictionary<string, decimal> DefaultRegionRates = new(StringComparer.OrdinalIgnoreCase)
    {
        ["US-TX"] = 0.0825m,
        ["US-OK"] = 0.045m,
        ["US-NM"] = 0.05125m,
        ["US-AR"] = 0.065m,
        ["US-CA"] = 0.0725m,
        ["US-WA"] = 0.065m,
        ["CA-ON"] = 0.13m,
        ["GB"] = 0.20m,
        ["DE"] = 0.19m,
    };

    private readonly Dictionary<string, decimal> _regionRates;

    /// <summary>Creates a calculator.</summary>
    /// <param name="regionRates">Rates as fractions (0.0825 is 8.25%), or <see langword="null"/> for the built-in table.</param>
    /// <param name="defaultRate">Rate for regions that are not in the table, between 0 and 1.</param>
    /// <exception cref="ArgumentOutOfRangeException">A rate is outside 0-1.</exception>
    public TaxCalculator(IReadOnlyDictionary<string, decimal>? regionRates = null, decimal defaultRate = DefaultRate)
    {
        ValidateRate(defaultRate, nameof(defaultRate));

        _regionRates = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        foreach (var (region, rate) in regionRates ?? DefaultRegionRates)
        {
            ValidateRate(rate, nameof(regionRates));
            _regionRates[region.Trim()] = rate;
        }

        FallbackRate = defaultRate;
    }

    /// <summary>A calculator with the built-in region table and <see cref="DefaultRate"/>.</summary>
    public static TaxCalculator Default { get; } = new();

    /// <summary>The rate used when a region is unknown.</summary>
    public decimal FallbackRate { get; }

    /// <summary>Returns the tax rate (a fraction) for <paramref name="region"/>.</summary>
    public decimal GetRate(string? region)
    {
        if (string.IsNullOrWhiteSpace(region))
        {
            return FallbackRate;
        }

        var key = region.Trim();
        if (_regionRates.TryGetValue(key, out var exact))
        {
            return exact;
        }

        var separator = key.IndexOf('-');
        if (separator > 0 && _regionRates.TryGetValue(key[..separator], out var country))
        {
            return country;
        }

        return FallbackRate;
    }

    /// <summary>Returns the tax on <paramref name="taxableAmount"/>, rounded to cents (halves away from zero).</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="taxableAmount"/> is negative.</exception>
    public decimal Calculate(decimal taxableAmount, string? region = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(taxableAmount);
        return Money.Round(taxableAmount * GetRate(region));
    }

    private static void ValidateRate(decimal rate, string parameterName)
    {
        if (rate is < 0m or > 1m)
        {
            throw new ArgumentOutOfRangeException(parameterName, rate, "A tax rate is a fraction between 0 and 1 (0.0825 is 8.25%).");
        }
    }
}
