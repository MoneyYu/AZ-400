namespace Northwind.OrderOps.IntegrationTests.Pages;

public class FeatureFlagTests(OrderOpsFactory app) : IClassFixture<OrderOpsFactory>
{
    private static readonly string[] Personas = ["alice", "bob", "beta"];

    private static async Task<Dictionary<string, bool>> ExpressByPersonaAsync(OrderOpsFactory factory)
    {
        var result = new Dictionary<string, bool>();
        foreach (var persona in Personas)
        {
            using var client = factory.CreateAppClient(persona);
            result[persona] = (await client.PageAsync("/")).Body!.GetAttribute("data-express") == "on";
        }

        return result;
    }

    [Fact]
    public async Task As_shipped_the_express_rollout_splits_alice_and_bob_and_always_includes_beta()
    {
        await using var shipped = new OrderOpsFactory(new FactoryOptions { Flags = null });

        Assert.Equal(new Dictionary<string, bool> { ["alice"] = true, ["bob"] = false, ["beta"] = true }, await ExpressByPersonaAsync(shipped));

        using var client = shipped.CreateAppClient("bob");
        var bar = (await client.PageAsync("/")).FlagBar();
        Assert.Equal(new Dictionary<string, bool> { ["BulkDiscountCalculator"] = false, ["ExpressCheckoutUI"] = false, ["DarkLaunchRecommendations"] = true }, bar);
    }

    [Theory]
    [InlineData(100, true, true, true)]
    [InlineData(0, false, false, true)]
    public async Task The_rollout_percentage_moves_alice_and_bob_but_never_beta(int percentage, bool alice, bool bob, bool beta)
    {
        await using var factory = new OrderOpsFactory(new FactoryOptions { Flags = new TestFlags(ExpressPercentage: percentage) });

        Assert.Equal(new Dictionary<string, bool> { ["alice"] = alice, ["bob"] = bob, ["beta"] = beta }, await ExpressByPersonaAsync(factory));
    }

    [Fact]
    public async Task A_flag_that_is_switched_off_is_off_for_everyone_including_beta()
    {
        await using var factory = new OrderOpsFactory(new FactoryOptions { Flags = new TestFlags(Express: false) });

        Assert.Equal(new Dictionary<string, bool> { ["alice"] = false, ["bob"] = false, ["beta"] = false }, await ExpressByPersonaAsync(factory));
    }

    [Fact]
    public async Task A_flag_change_shows_on_the_next_request_without_a_restart()
    {
        await using var factory = new OrderOpsFactory(new FactoryOptions { Flags = new TestFlags(ExpressPercentage: 0) });
        using var client = factory.CreateAppClient("alice");
        Assert.Equal("off", (await client.PageAsync("/")).Body!.GetAttribute("data-express"));

        var configuration = (IConfigurationRoot)factory.Service<IConfiguration>();
        configuration["feature_management:feature_flags:1:conditions:client_filters:0:parameters:Audience:DefaultRolloutPercentage"] = "100";
        configuration.Reload();

        Assert.Equal("on", (await client.PageAsync("/")).Body!.GetAttribute("data-express"));
    }

    [Fact]
    public async Task Express_checkout_is_a_visible_difference_on_the_new_order_page()
    {
        using var alice = app.CreateAppClient("alice");
        using var bob = app.CreateAppClient("bob");

        var express = await alice.PageAsync("/orders/new");
        var classic = await bob.PageAsync("/orders/new");

        Assert.Equal("on", express.Body!.GetAttribute("data-express"));
        Assert.NotNull(express.QuerySelector("[data-express-pill]"));
        Assert.NotNull(express.QuerySelector("form[data-order-form=express]"));
        Assert.NotNull(express.QuerySelector("[data-express-grid]"));
        Assert.NotNull(express.QuerySelector("[data-express-summary]"));
        Assert.Null(express.QuerySelector("form[data-order-form=classic]"));
        Assert.Equal("One page, one click", express.TextOf("h1"));

        Assert.Equal("off", classic.Body!.GetAttribute("data-express"));
        Assert.Null(classic.QuerySelector("[data-express-pill]"));
        Assert.NotNull(classic.QuerySelector("form[data-order-form=classic]"));
        Assert.Null(classic.QuerySelector("[data-express-grid]"));
        Assert.Equal("Place an order", classic.TextOf("h1"));
        Assert.Equal(5, classic.QuerySelectorAll("[data-line]").Length);
    }

    [Fact]
    public async Task The_express_form_takes_the_delivery_details_from_the_latest_order_of_the_customer_of_the_persona()
    {
        using var alice = app.CreateAppClient("alice");

        var page = await alice.PageAsync("/orders/new");

        var fields = page.FormFields("form[data-order-form=express]").ToDictionary(field => field.Key, field => field.Value);
        Assert.Equal(("Brazos Packaging Systems", "Tessa Nguyen", "1640 Corrugator Way", "Waco"), (fields["CustomerName"], fields["ContactName"], fields["AddressLine1"], fields["City"]));
        Assert.All(Enumerable.Range(0, 6), index => Assert.Equal(string.Empty, fields[$"Lines[{index}].Quantity"]));
    }

    [Fact]
    public async Task An_older_order_can_be_copied_into_the_express_form()
    {
        using var alice = app.CreateAppClient("alice");

        var page = await alice.PageAsync("/orders/new?from=ORD-NW-2025-0101");

        Assert.Equal("ORD-NW-2025-0101", page.TextOf("a.mono[href='/orders/ORD-NW-2025-0101']"));
        Assert.Equal("10", page.Find("[data-grid-row][data-sku=VLV-400] [data-qty]").GetAttribute("value"));
        Assert.True(string.IsNullOrEmpty(page.Find("[data-grid-row][data-sku=PMP-330] [data-qty]").GetAttribute("value")));
    }

    [Fact]
    public async Task The_classic_form_starts_blank()
    {
        using var bob = app.CreateAppClient("bob");

        var page = await bob.PageAsync("/orders/new");

        var fields = page.FormFields("form[data-order-form=classic]").ToDictionary(field => field.Key, field => field.Value);
        Assert.Equal(string.Empty, fields["CustomerName"]);
        Assert.All(Enumerable.Range(0, 5), index => Assert.Equal(string.Empty, fields[$"Lines[{index}].Sku"]));
    }

    [Fact]
    public async Task The_persona_switcher_lists_the_three_personas_with_their_in_app_labels()
    {
        using var client = app.CreateAppClient("bob");

        var page = await client.PageAsync("/");

        Assert.Equal(["alice", "bob", "beta"], page.QuerySelectorAll("a[data-persona-link]").Select(link => link.GetAttribute("data-persona-link")));
        Assert.All(page.QuerySelectorAll("a[data-persona-link]"), link => Assert.EndsWith("persona=" + link.GetAttribute("data-persona-link"), link.GetAttribute("href")));
        Assert.Equal("bob", page.Find("a.is-active[data-persona-link]").GetAttribute("data-persona-link"));
        Assert.Equal("Standard user · bucketed by the rollout hash", page.TextOf("[data-persona-label]"));

        using var beta = app.CreateAppClient("beta");
        Assert.Equal("Beta group · always targeted", (await beta.PageAsync("/")).TextOf("[data-persona-label]"));
    }

    [Fact]
    public async Task A_persona_chosen_in_the_address_is_remembered_in_a_cookie()
    {
        using var client = app.CreateAppClient();

        using var chosen = await client.GetAsync("/?persona=bob");
        var cookie = Assert.Single(chosen.Headers.GetValues("Set-Cookie"), value => value.StartsWith("nw_persona=", StringComparison.Ordinal));
        var later = await client.PageAsync("/");

        Assert.StartsWith("nw_persona=bob;", cookie);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("bob", later.Body!.GetAttribute("data-persona"));
    }

    [Fact]
    public async Task The_address_beats_the_header_and_the_header_beats_the_cookie()
    {
        using var client = app.CreateAppClient("alice");
        client.DefaultRequestHeaders.Add("Cookie", "nw_persona=bob");

        using var cookieAndHeader = await client.GetAsync("/");
        using var withQuery = await client.GetAsync("/?persona=beta");

        Assert.Equal("alice", cookieAndHeader.Headers.GetValues("X-Demo-Persona").Single());
        Assert.Equal("beta", withQuery.Headers.GetValues("X-Demo-Persona").Single());
    }

    [Fact]
    public async Task An_unknown_persona_is_ignored_and_sets_no_cookie()
    {
        using var client = app.CreateAppClient();

        using var response = await client.GetAsync("/?persona=mallory");

        var cookies = response.Headers.TryGetValues("Set-Cookie", out var values) ? values : [];
        Assert.DoesNotContain(cookies, value => value.StartsWith("nw_persona=", StringComparison.Ordinal));
        Assert.Equal("alice", response.Headers.GetValues("X-Demo-Persona").Single());
    }

    [Fact]
    public async Task The_flag_matrix_shows_the_fifty_percent_rollout_for_every_persona()
    {
        using var client = app.CreateAppClient("bob");

        var page = await client.PageAsync("/flags");

        string State(string flag, string persona) => page.Find($"[data-flag-cell='{flag}:{persona}']").GetAttribute("data-state")!;
        Assert.Equal(["on", "off", "on"], Personas.Select(persona => State("ExpressCheckoutUI", persona)));
        Assert.Equal(["off", "off", "off"], Personas.Select(persona => State("BulkDiscountCalculator", persona)));
        Assert.Equal(["on", "on", "on"], Personas.Select(persona => State("DarkLaunchRecommendations", persona)));
        Assert.Contains("Beta", page.TextOf("[data-persona-card=beta]"));
        Assert.Contains("you", page.TextOf("[data-persona-card=bob]"));
    }

    [Fact]
    public async Task The_flag_bars_in_the_header_and_the_footer_show_the_same_flags_as_the_api()
    {
        using var client = app.CreateAppClient("bob");

        var page = await client.PageAsync("/");
        var info = await (await client.GetAsync("/api/info")).JsonAsync();

        var expected = info.GetProperty("features").EnumerateObject().ToDictionary(flag => flag.Name, flag => flag.Value.GetBoolean());
        Assert.Equal(2, page.QuerySelectorAll("[data-flag-bar]").Length);
        Assert.Equal(expected, page.FlagBar(0));
        Assert.Equal(expected, page.FlagBar(1));
    }
}
