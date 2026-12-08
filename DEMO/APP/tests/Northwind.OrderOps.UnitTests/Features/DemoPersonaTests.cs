using Microsoft.AspNetCore.Http;
using Northwind.OrderOps.UnitTests.Support;

namespace Northwind.OrderOps.UnitTests.Features;

public class DemoPersonaTests
{
    private static DefaultHttpContext Request(string? query = null, string? header = null, string? cookie = null)
    {
        var context = new DefaultHttpContext();
        if (query is not null)
        {
            context.Request.QueryString = new QueryString($"?{DemoPersonas.QueryName}={Uri.EscapeDataString(query)}");
        }

        if (header is not null)
        {
            context.Request.Headers[DemoPersonas.HeaderName] = header;
        }

        if (cookie is not null)
        {
            context.Request.Headers.Cookie = $"{DemoPersonas.CookieName}={Uri.EscapeDataString(cookie)}";
        }

        return context;
    }

    [Fact]
    public void Without_any_hint_the_visitor_is_alice() =>
        Assert.Same(DemoPersonas.Alice, DemoPersonas.Resolve(Request()));

    [Theory]
    [InlineData("bob", "beta", "alice", "bob")]
    [InlineData(null, "beta", "bob", "beta")]
    [InlineData(null, null, "bob", "bob")]
    [InlineData("nobody", "bob", null, "bob")]
    [InlineData("nobody", "somebody", "beta", "beta")]
    [InlineData(" BETA ", null, null, "beta")]
    public void Query_wins_over_header_and_header_over_cookie(string? query, string? header, string? cookie, string expected) =>
        Assert.Equal(expected, DemoPersonas.Resolve(Request(query, header, cookie)).Id);

    [Fact]
    public void The_persona_is_resolved_once_per_request()
    {
        var context = Request(query: "bob");
        Assert.Same(DemoPersonas.Bob, DemoPersonas.Resolve(context));

        context.Request.QueryString = new QueryString("?persona=beta");

        Assert.Same(DemoPersonas.Bob, DemoPersonas.Resolve(context));
        Assert.Same(DemoPersonas.Beta, DemoPersonas.FromQuery(context));
    }

    [Fact]
    public void Persona_ids_and_groups_match_the_flag_definitions()
    {
        Assert.Equal(["alice", "bob", "beta"], DemoPersonas.All.Select(persona => persona.Id));

        var beta = DemoPersonas.Beta.ToTargetingContext();
        Assert.Equal("beta", beta.UserId);
        Assert.Equal(["Beta"], beta.Groups);

        Assert.All([DemoPersonas.Alice, DemoPersonas.Bob], persona => Assert.Empty(persona.ToTargetingContext().Groups!));
    }

    [Fact]
    public async Task The_targeting_accessor_describes_the_persona_of_the_current_request()
    {
        var accessor = new StubHttpContextAccessor { HttpContext = Request(query: "beta") };
        var targeting = new DemoTargetingContextAccessor(accessor);

        var context = await targeting.GetContextAsync();

        Assert.Equal("beta", context.UserId);
        Assert.Equal(["Beta"], context.Groups);
    }

    [Fact]
    public async Task Background_work_without_a_request_is_treated_as_the_default_persona()
    {
        var targeting = new DemoTargetingContextAccessor(new StubHttpContextAccessor());

        var context = await targeting.GetContextAsync();

        Assert.Equal("alice", context.UserId);
    }
}
