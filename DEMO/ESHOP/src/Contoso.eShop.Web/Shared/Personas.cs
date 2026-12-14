namespace Contoso.eShop.Hosting;

public static class Personas
{
    public const string CookieName = "eshop_persona";
    public static readonly string[] All = ["alice", "bob", "beta", "vip"];

    public static string Current(HttpContext context)
    {
        var value = context.Request.Cookies[CookieName];
        return All.FirstOrDefault(persona => string.Equals(persona, value, StringComparison.OrdinalIgnoreCase)) ?? "alice";
    }

    public static bool IsValid(string? persona) =>
        All.Any(value => string.Equals(value, persona, StringComparison.OrdinalIgnoreCase));
}
