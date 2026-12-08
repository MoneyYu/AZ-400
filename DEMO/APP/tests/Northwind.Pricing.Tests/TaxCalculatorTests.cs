namespace Northwind.Pricing.Tests;

public class TaxCalculatorTests
{
    public static TheoryData<string?, decimal> RegionRates => new()
    {
        { "US-TX", 0.0825m },
        { "us-tx", 0.0825m },
        { "  US-OK  ", 0.045m },
        { "US-NM", 0.05125m },
        { "CA-ON", 0.13m },
        { "GB", 0.20m },
        { "GB-ENG", 0.20m },
        { "DE-BY", 0.19m },
        { "US-ZZ", TaxCalculator.DefaultRate },
        { "FR", TaxCalculator.DefaultRate },
        { null, TaxCalculator.DefaultRate },
        { "", TaxCalculator.DefaultRate },
        { "   ", TaxCalculator.DefaultRate },
    };

    [Theory]
    [MemberData(nameof(RegionRates))]
    public void Rate_is_found_by_exact_region_then_country_then_default(string? region, decimal expected)
    {
        Assert.Equal(expected, TaxCalculator.Default.GetRate(region));
    }

    [Fact]
    public void Calculate_rounds_to_cents_like_the_seed_orders()
    {
        // ORD-NW-2025-0101: subtotal 1,382.40 less a 50.00 discount leaves 1,332.40; 8.25% of that is 109.923.
        Assert.Equal(109.92m, TaxCalculator.Default.Calculate(1332.40m, "US-TX"));
    }

    [Fact]
    public void Calculate_rounds_halves_away_from_zero()
    {
        var calculator = new TaxCalculator(new Dictionary<string, decimal> { ["ZZ"] = 0.05m });

        // 5% of 0.10 is exactly 0.005; banker's rounding would return 0.00.
        Assert.Equal(0.01m, calculator.Calculate(0.10m, "ZZ"));
    }

    [Fact]
    public void Zero_is_taxed_at_zero()
    {
        Assert.Equal(0m, TaxCalculator.Default.Calculate(0m, "US-TX"));
    }

    [Fact]
    public void Negative_taxable_amount_is_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => TaxCalculator.Default.Calculate(-1m, "US-TX"));
    }

    [Fact]
    public void A_supplied_table_replaces_the_built_in_regions()
    {
        var calculator = new TaxCalculator(new Dictionary<string, decimal> { ["US-TX"] = 0.01m }, defaultRate: 0.10m);

        Assert.Equal(0.01m, calculator.GetRate("us-tx"));
        Assert.Equal(0.10m, calculator.GetRate("GB"));
        Assert.Equal(0.10m, calculator.FallbackRate);
    }

    [Theory]
    [InlineData(-0.01)]
    [InlineData(1.01)]
    public void Rates_outside_zero_to_one_are_rejected(double rate)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new TaxCalculator(defaultRate: (decimal)rate));
        Assert.Throws<ArgumentOutOfRangeException>(() => new TaxCalculator(new Dictionary<string, decimal> { ["XX"] = (decimal)rate }));
    }
}
