# Northwind.Pricing

> English is the primary version. [Traditional Chinese](README.zh-TW.md)

Quote, bulk-discount and sales-tax calculations for the Northwind OrderOps classroom demo (AZ-400).

```csharp
using Northwind.Pricing;

var quote = PricingQuote.Create(
    [new PricingLine("BRG-204", 12, 12.60m)],
    new PricingQuoteOptions { TaxRegion = "US-TX", BulkDiscount = BulkDiscountCalculator.Default });

Console.WriteLine($"{quote.Subtotal} - {quote.Discount} + {quote.Tax} = {quote.Total}");
```

Leave `BulkDiscount` unset to price at list prices. `PricingInfo.Version` reports the SemVer of the loaded build, for
example `1.1.0` for a release or `1.1.0-beta.1` for a prerelease.
