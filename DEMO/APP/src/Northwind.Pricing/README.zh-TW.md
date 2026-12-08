# Northwind.Pricing

> 本文為英文主版的繁體中文翻譯。[English](README.md)

此專案提供 Northwind OrderOps 課堂 Demo 使用的報價、批次折扣與營業稅計算。

```csharp
using Northwind.Pricing;

var quote = PricingQuote.Create(
    [new PricingLine("BRG-204", 12, 12.60m)],
    new PricingQuoteOptions { TaxRegion = "US-TX", BulkDiscount = BulkDiscountCalculator.Default });

Console.WriteLine($"{quote.Subtotal} - {quote.Discount} + {quote.Tax} = {quote.Total}");
```

不要設定 `BulkDiscount` 時會以原價計算。`PricingInfo.Version` 顯示目前載入組件的 SemVer，例如
正式版 `1.1.0` 或預覽版 `1.1.0-beta.1`。
