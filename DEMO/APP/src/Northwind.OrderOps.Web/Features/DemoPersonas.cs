using Microsoft.FeatureManagement.FeatureFilters;

namespace Northwind.OrderOps.Web.Features;

/// <summary>A demo user. Personas replace a login so a class can look at one rollout from several points of view.</summary>
/// <param name="Id">Targeting user id: exactly what the targeting filter sees (<c>alice</c>, <c>bob</c>, <c>beta</c>).</param>
/// <param name="DisplayName">Name shown in the header.</param>
/// <param name="Role">Job title shown under the name.</param>
/// <param name="CustomerName">The seed customer this persona orders for; the express form is prefilled from its latest order.</param>
/// <param name="Label">Short audience label shown next to the name.</param>
/// <param name="Groups">Targeting groups the persona belongs to.</param>
public sealed record DemoPersona(string Id, string DisplayName, string Role, string CustomerName, string Label, IReadOnlyList<string> Groups)
{
    public string Initial => DisplayName[..1].ToUpperInvariant();

    public TargetingContext ToTargetingContext() => new() { UserId = Id, Groups = Groups };
}

/// <summary>
/// The three personas and the rules that pick one for a request: <c>?persona=</c> first, then the
/// <c>X-Demo-Persona</c> header, then the <c>nw_persona</c> cookie, then <c>alice</c>.
/// </summary>
public static class DemoPersonas
{
    public const string QueryName = "persona";
    public const string HeaderName = "X-Demo-Persona";
    public const string CookieName = "nw_persona";

    private const string ItemKey = "Northwind.OrderOps.Persona";

    public static DemoPersona Alice { get; } = new(
        "alice",
        "Alice",
        "Purchasing lead",
        "Brazos Packaging Systems",
        "Standard user · bucketed by the rollout hash",
        []);

    public static DemoPersona Bob { get; } = new(
        "bob",
        "Bob",
        "Plant manager",
        "Cobalt Ridge Waterworks",
        "Standard user · bucketed by the rollout hash",
        []);

    public static DemoPersona Beta { get; } = new(
        "beta",
        "Beta tester",
        "Early-access customer",
        "Trinity Foundry Automation",
        "Beta group · always targeted",
        ["Beta"]);

    public static IReadOnlyList<DemoPersona> All { get; } = [Alice, Bob, Beta];

    public static DemoPersona Default => Alice;

    public static DemoPersona? Find(string? id) =>
        string.IsNullOrWhiteSpace(id) ? null : All.FirstOrDefault(persona => string.Equals(persona.Id, id.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The persona of the current request. Resolved once and kept in <see cref="HttpContext.Items"/>.</summary>
    public static DemoPersona Resolve(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.Items.TryGetValue(ItemKey, out var cached) && cached is DemoPersona persona)
        {
            return persona;
        }

        var resolved = FromQuery(context)
            ?? Find(context.Request.Headers[HeaderName].ToString())
            ?? Find(context.Request.Cookies[CookieName])
            ?? Default;

        context.Items[ItemKey] = resolved;
        return resolved;
    }

    /// <summary>The persona named by <c>?persona=</c>, if it names a known one. The middleware stores it in the cookie.</summary>
    public static DemoPersona? FromQuery(HttpContext context) => Find(context.Request.Query[QueryName].ToString());
}
