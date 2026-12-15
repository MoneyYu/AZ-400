namespace Contoso.eShop.Core;

public sealed class BasketWriteOutcomeUnknownException()
    : InvalidOperationException("The basket update may have been saved. Check it before retrying.");
