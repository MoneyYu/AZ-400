namespace Contoso.eShop.Core;

public sealed class BasketConcurrencyException() : InvalidOperationException("The basket changed during the operation.");
