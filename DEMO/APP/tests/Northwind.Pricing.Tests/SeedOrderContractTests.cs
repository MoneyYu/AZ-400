using System.Text.Json;

namespace Northwind.Pricing.Tests;

/// <summary>Keeps the library and the seed orders in sample-data in agreement.</summary>
public class SeedOrderContractTests
{
    [SeedDataFact]
    public void Every_seed_order_adds_up_with_the_library_tax_rule()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(SeedData.Path("seed-orders.json")));
        var orders = document.RootElement.EnumerateArray().ToList();
        Assert.NotEmpty(orders);

        foreach (var order in orders)
        {
            var id = order.GetProperty("id").GetString();
            var lines = order.GetProperty("lineItems").EnumerateArray()
                .Select(item => new PricingLine(
                    item.GetProperty("sku").GetString()!,
                    item.GetProperty("quantity").GetInt32(),
                    item.GetProperty("unitPrice").GetDecimal()))
                .ToList();
            var storedLineTotals = order.GetProperty("lineItems").EnumerateArray()
                .Select(item => item.GetProperty("lineTotal").GetDecimal())
                .ToList();

            var list = PricingQuote.Create(lines);

            Assert.True(storedLineTotals.SequenceEqual(list.Lines.Select(line => line.GrossAmount)), $"{id}: line totals differ.");
            Assert.True(order.GetProperty("subtotal").GetDecimal() == list.Subtotal, $"{id}: subtotal differs.");

            var discount = order.GetProperty("discount").GetDecimal();
            var tax = TaxCalculator.Default.Calculate(list.Subtotal - discount, "US-TX");
            Assert.True(order.GetProperty("tax").GetDecimal() == tax, $"{id}: tax differs.");
            Assert.True(order.GetProperty("total").GetDecimal() == list.Subtotal - discount + tax, $"{id}: total differs.");
        }
    }
}
