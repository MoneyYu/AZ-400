namespace Northwind.OrderOps.UnitTests.Services;

public class OrderIdsTests
{
    [Theory]
    [InlineData(2026, 112, "ORD-NW-2026-0112")]
    [InlineData(2026, 1, "ORD-NW-2026-0001")]
    [InlineData(2026, 12345, "ORD-NW-2026-12345")]
    public void Ids_are_prefix_year_and_a_four_digit_running_number(int year, int sequence, string expected) =>
        Assert.Equal(expected, OrderIds.Format(year, sequence));

    [Theory]
    [InlineData("ORD-NW-2026-0112", true)]
    [InlineData("ord-nw-2026-0112", true)]
    [InlineData("custom-id-7", true)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("ORD_NW_2026", false)]
    [InlineData("ORD NW", false)]
    [InlineData("../seed-orders", false)]
    [InlineData("ORD-NW-2026-0112.json", false)]
    public void Only_letters_digits_and_dashes_may_end_up_in_a_file_name_or_key(string? id, bool expected) =>
        Assert.Equal(expected, OrderIds.IsValid(id));

    [Fact]
    public void An_id_longer_than_64_characters_is_not_valid()
    {
        Assert.True(OrderIds.IsValid(new string('a', 64)));
        Assert.False(OrderIds.IsValid(new string('a', 65)));
    }

    [Theory]
    [InlineData("ord-nw-2026-0112", "ORD-NW-2026-0112")]
    [InlineData("Ord-Nw-2026-9", "ORD-NW-2026-9")]
    [InlineData("ORD-NW-2026-0112", "ORD-NW-2026-0112")]
    [InlineData("ord-nw-seed-0001", "ORD-NW-SEED-0001")]
    [InlineData("Ord-Nw-Seed-0225", "ORD-NW-SEED-0225")]
    [InlineData("ord-nw-seed-1", "ord-nw-seed-1")]
    [InlineData("custom-id", "custom-id")]
    [InlineData("ord-nw-26-1", "ord-nw-26-1")]
    public void Order_numbers_are_upper_cased_and_anything_else_is_left_alone(string typed, string expected) =>
        Assert.Equal(expected, OrderIds.Canonical(typed));

    [Fact]
    public void The_next_number_is_one_above_the_highest_of_that_year_ignoring_other_years_and_malformed_ids()
    {
        string[] existing =
        [
            "ORD-NW-2026-0004",
            "ord-nw-2026-0011",
            "ORD-NW-2026-0002",
            "ORD-NW-2025-0900",
            "ORD-NW-2026-ABC",
            "ORD-NW-2026-12345678901",
            "custom-id",
        ];

        Assert.Equal("ORD-NW-2026-0012", OrderIds.Next(existing, 2026));
        Assert.Equal("ORD-NW-2025-0901", OrderIds.Next(existing, 2025));
        Assert.Equal("ORD-NW-2027-0001", OrderIds.Next(existing, 2027));
        Assert.Equal("ORD-NW-2026-0001", OrderIds.Next([], 2026));
    }
}
