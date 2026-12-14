namespace Contoso.eShop.Core;

public sealed record PurchaseResult(Order Order, bool Created, bool BasketCleared);
