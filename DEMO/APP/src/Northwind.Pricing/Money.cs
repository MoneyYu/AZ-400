namespace Northwind.Pricing;

internal static class Money
{
    /// <summary>Rounds to cents, with halves going away from zero (8.125 becomes 8.13).</summary>
    public static decimal Round(decimal value) => decimal.Round(value, 2, MidpointRounding.AwayFromZero);
}
