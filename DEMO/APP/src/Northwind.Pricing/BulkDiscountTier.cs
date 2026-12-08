namespace Northwind.Pricing;

/// <summary>A quantity threshold and the discount earned from that quantity upwards.</summary>
/// <param name="MinQuantity">Smallest line quantity that earns the discount.</param>
/// <param name="Percent">Discount as a percentage of the line amount (6 means 6%).</param>
public readonly record struct BulkDiscountTier(int MinQuantity, decimal Percent);
