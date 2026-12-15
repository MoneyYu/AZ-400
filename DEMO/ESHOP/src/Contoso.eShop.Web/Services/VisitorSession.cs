using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace Contoso.eShop.Web.Services;

public sealed class VisitorSession(IDataProtectionProvider provider)
{
    private const string CookieName = "eshop_visitor";
    private const string ContextKey = "Contoso.eShop.Visitor";
    private readonly IDataProtector _protector = provider.CreateProtector("Contoso.eShop.Visitor.v1");

    public string GetId(HttpContext context)
    {
        if (context.Items.TryGetValue(ContextKey, out var cached) && cached is string current)
        {
            return current;
        }

        var cookie = context.Request.Cookies[CookieName];
        if (!string.IsNullOrWhiteSpace(cookie))
        {
            try
            {
                var existing = _protector.Unprotect(cookie);
                if (existing.Length == 32 && existing.All(char.IsAsciiHexDigit))
                {
                    context.Items[ContextKey] = existing;
                    return existing;
                }
            }
            catch (Exception exception) when (exception is CryptographicException or FormatException or ArgumentException)
            {
            }
        }

        var id = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        context.Items[ContextKey] = id;
        context.Response.Cookies.Append(CookieName, _protector.Protect(id), new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Lax,
            Secure = context.Request.IsHttps,
            IsEssential = true,
            Path = "/",
            MaxAge = TimeSpan.FromDays(365),
        });
        return id;
    }
}
