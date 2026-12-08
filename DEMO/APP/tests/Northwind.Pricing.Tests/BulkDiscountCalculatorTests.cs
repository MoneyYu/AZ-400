namespace Northwind.Pricing.Tests;

public class BulkDiscountCalculatorTests
{
    [Theory]
    [InlineData(1, 0)]
    [InlineData(9, 0)]
    [InlineData(10, 3)]
    [InlineData(24, 3)]
    [InlineData(25, 6)]
    [InlineData(49, 6)]
    [InlineData(50, 10)]
    [InlineData(99, 10)]
    [InlineData(100, 15)]
    [InlineData(5000, 15)]
    public void Default_tiers_award_the_highest_percentage_the_quantity_qualifies_for(int quantity, int expectedPercent)
    {
        Assert.Equal((decimal)expectedPercent, BulkDiscountCalculator.Default.GetDiscountPercent(quantity));
    }

    [Fact]
    public void Maximum_percentage_caps_the_tier_lookup()
    {
        var capped = new BulkDiscountCalculator(maxPercent: 12m);

        Assert.Equal(10m, capped.GetDiscountPercent(50));
        Assert.Equal(12m, capped.GetDiscountPercent(100));
        Assert.Equal(12m, capped.GetDiscountPercent(500));
    }

    [Fact]
    public void A_zero_cap_switches_every_discount_off()
    {
        var off = new BulkDiscountCalculator(maxPercent: 0m);

        Assert.Equal(0m, off.GetDiscountPercent(1000));
        Assert.Equal(0m, off.GetDiscountAmount(1000, 25m));
    }

    [Fact]
    public void Custom_tiers_are_sorted_and_honoured()
    {
        var calculator = new BulkDiscountCalculator(
            [new BulkDiscountTier(100, 20m), new BulkDiscountTier(10, 5m)],
            maxPercent: 20m);

        Assert.Equal(new[] { 10, 100 }, calculator.Tiers.Select(tier => tier.MinQuantity));
        Assert.Equal(0m, calculator.GetDiscountPercent(9));
        Assert.Equal(5m, calculator.GetDiscountPercent(99));
        Assert.Equal(20m, calculator.GetDiscountPercent(100));
    }

    [Fact]
    public void Discount_amount_rounds_halves_away_from_zero()
    {
        // 25 x 19.99 = 499.75, 6% of that is 29.985 which must become 29.99 (banker's rounding would give 29.98).
        Assert.Equal(29.99m, BulkDiscountCalculator.Default.GetDiscountAmount(25, 19.99m));
    }

    [Fact]
    public void Discount_amount_is_zero_below_the_first_tier()
    {
        Assert.Equal(0m, BulkDiscountCalculator.Default.GetDiscountAmount(9, 1000m));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void Quantity_below_one_is_rejected(int quantity)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => BulkDiscountCalculator.Default.GetDiscountPercent(quantity));
    }

    [Fact]
    public void Negative_unit_price_is_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => BulkDiscountCalculator.Default.GetDiscountAmount(10, -0.01m));
    }

    [Fact]
    public void Invalid_tiers_are_rejected()
    {
        Assert.Throws<ArgumentException>(() => new BulkDiscountCalculator([new BulkDiscountTier(0, 5m)]));
        Assert.Throws<ArgumentException>(() => new BulkDiscountCalculator([new BulkDiscountTier(10, 101m)]));
        Assert.Throws<ArgumentException>(() => new BulkDiscountCalculator([new BulkDiscountTier(10, -1m)]));
        Assert.Throws<ArgumentException>(() => new BulkDiscountCalculator([new BulkDiscountTier(10, 3m), new BulkDiscountTier(10, 4m)]));
        Assert.Throws<ArgumentOutOfRangeException>(() => new BulkDiscountCalculator(maxPercent: 101m));
        Assert.Throws<ArgumentOutOfRangeException>(() => new BulkDiscountCalculator(maxPercent: -1m));
    }

    [Fact]
    public void Default_tiers_are_ascending_so_a_larger_quantity_never_earns_less()
    {
        var previous = 0m;
        for (var quantity = 1; quantity <= 300; quantity++)
        {
            var percent = BulkDiscountCalculator.Default.GetDiscountPercent(quantity);
            Assert.True(percent >= previous, $"Quantity {quantity} earns {percent}% which is less than {previous}%.");
            previous = percent;
        }
    }
}
