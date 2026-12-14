namespace Contoso.eShop.Core;

public sealed record OrderItem(string Sku, int Quantity, decimal UnitPrice, decimal LineTotal);
