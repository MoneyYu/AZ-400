using Microsoft.FeatureManagement.FeatureFilters;

namespace Northwind.OrderOps.Web.Features;

/// <summary>
/// Tells the Microsoft.FeatureManagement targeting filter who is asking: the demo persona of the current request.
/// </summary>
/// <remarks>
/// This is the whole "login" of the demo. A real application would build the context from the signed-in user's id and groups.
/// </remarks>
public sealed class DemoTargetingContextAccessor(IHttpContextAccessor httpContextAccessor) : ITargetingContextAccessor
{
    public ValueTask<TargetingContext> GetContextAsync()
    {
        var persona = httpContextAccessor.HttpContext is { } context ? DemoPersonas.Resolve(context) : DemoPersonas.Default;
        return ValueTask.FromResult(persona.ToTargetingContext());
    }
}
