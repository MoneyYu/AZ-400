using System.ComponentModel.DataAnnotations;

namespace Contoso.eShop.Web.Models;

public sealed class CheckoutInput
{
    [Required, StringLength(100)]
    public string Name { get; set; } = "";

    [Required, EmailAddress, StringLength(254)]
    public string Email { get; set; } = "";

    [Required, StringLength(32)]
    public string Phone { get; set; } = "";

    [Required, StringLength(160)]
    public string Line1 { get; set; } = "";

    [Required, StringLength(100)]
    public string City { get; set; } = "";

    [Required, StringLength(100)]
    public string State { get; set; } = "";

    [Required, StringLength(24)]
    public string PostalCode { get; set; } = "";

    [Required, StringLength(100)]
    public string Country { get; set; } = "";
}

public sealed record CheckoutTicket(
    string VisitorId,
    string Variant,
    string RunId,
    bool Measured,
    bool Preview,
    string Stage,
    long BasketRevision,
    string BasketFingerprint,
    CheckoutInput? Address);

public sealed record CheckoutPage(
    string Variant,
    bool Preview,
    string Ticket,
    CheckoutInput Input,
    BasketPage Basket);
