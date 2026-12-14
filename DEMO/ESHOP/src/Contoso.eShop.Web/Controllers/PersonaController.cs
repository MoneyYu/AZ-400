using Contoso.eShop.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace Contoso.eShop.Web.Controllers;

public sealed class PersonaController : Controller
{
    [HttpPost("/Persona/Set")]
    public IActionResult Set(string? persona, string? returnUrl)
    {
        if (!Personas.IsValid(persona))
        {
            return BadRequest();
        }

        Response.Cookies.Append(Personas.CookieName, persona!.ToLowerInvariant(), new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Lax,
            Secure = Request.IsHttps,
            IsEssential = true,
            Path = "/",
            MaxAge = TimeSpan.FromDays(365),
        });
        return LocalRedirect(Url.IsLocalUrl(returnUrl) ? returnUrl! : "/Catalog");
    }
}
