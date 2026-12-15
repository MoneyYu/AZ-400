using Northwind.OrderOps.Web.Features;
using Northwind.Pricing;

namespace Northwind.OrderOps.IntegrationTests.Pages;

/// <summary>Every page renders for every persona and carries what a trainer points at: version, commit, slot, environment and flags.</summary>
public class PageSmokeTests(OrderOpsFactory app) : IClassFixture<OrderOpsFactory>
{
    private static readonly string[] Personas = ["alice", "bob", "beta"];

    private static readonly string[] FlagNames = ["BulkDiscountCalculator", "ExpressCheckoutUI", "DarkLaunchRecommendations"];

    private static readonly (string Url, string? Heading)[] Pages =
    [
        ("/", null),
        ("/catalog", "Industrial parts"),
        ("/catalog/PMP-330", "Centrifugal pump"),
        ("/catalog/pmp-330", "Centrifugal pump"),
        ("/orders", "Order book"),
        ("/orders/ORD-NW-2026-0103", "ORD-NW-2026-0103"),
        ("/orders/new", null),
        ("/orders/new?from=ORD-NW-2025-0101", null),
        ("/orders/new?sku=PMP-330&qty=3", null),
        ("/attachments", "Purchase orders and inspection reports"),
        ("/attachments/INV-FIXTURE-0101.pdf", "INV-FIXTURE-0101.pdf"),
        ("/flags", "Who sees what"),
        ("/keyvault", "Key Vault and App Configuration"),
        ("/diagnostics", "Simulate slow and failing requests"),
    ];

    public static TheoryData<string> PersonaIds => new(Personas);

    [Theory]
    [MemberData(nameof(PersonaIds))]
    public async Task Every_page_renders_with_the_build_the_slot_and_the_flags_in_the_header_and_the_footer(string persona)
    {
        var build = app.Service<BuildInfo>();
        using var client = app.CreateAppClient(persona);

        foreach (var (url, heading) in Pages)
        {
            using var response = await client.GetAsync(url);
            var page = await response.HtmlAsync();
            var where = $"{url} as {persona}";

            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{where} answered {(int)response.StatusCode}.");
            Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
            Assert.Equal(persona, page.Body!.GetAttribute("data-persona"));
            if (heading is not null)
            {
                Assert.True(heading == page.TextOf("h1"), $"{where}: the heading is '{page.TextOf("h1")}'.");
            }

            Assert.Equal("v" + build.Version, page.TextOf("[data-build=version]"));
            Assert.Equal(build.GitShaShort, page.TextOf("[data-build=sha]"));
            Assert.Equal("slot: local", page.TextOf("[data-build=slot]"));
            Assert.Equal("Development", page.TextOf("[data-build=environment]"));
            Assert.Equal("v" + build.Version, page.TextOf("[data-footer=version]"));
            Assert.Equal(build.GitShaShort, page.TextOf("[data-footer=sha]"));
            Assert.Equal("slot local", page.TextOf("[data-footer=slot]"));
            Assert.Equal("Development", page.TextOf("[data-footer=environment]"));
            Assert.Contains(PricingInfo.Version, page.TextOf("[data-footer=pricing]"));

            Assert.True(FlagNames.Order().SequenceEqual(page.FlagBar(0).Keys.Order()), $"{where}: the header flag bar lists {string.Join(", ", page.FlagBar(0).Keys)}.");
            Assert.Equal(page.FlagBar(0).OrderBy(chip => chip.Key), page.FlagBar(1).OrderBy(chip => chip.Key));
        }
    }

    [Theory]
    [MemberData(nameof(PersonaIds))]
    public async Task The_persona_switcher_marks_the_current_persona_and_explains_its_bucket(string persona)
    {
        using var client = app.CreateAppClient(persona);

        var page = await client.PageAsync("/catalog");

        var links = page.QuerySelectorAll("a.persona-btn[data-persona-link]").ToDictionary(link => link.GetAttribute("data-persona-link")!, link => link);
        Assert.Equal(Personas.Order(), links.Keys.Order());
        Assert.All(links, pair =>
        {
            Assert.Equal($"/catalog?persona={pair.Key}", pair.Value.GetAttribute("href"));
            Assert.Equal(pair.Key == persona, pair.Value.ClassList.Contains("is-active"));
        });
        Assert.Equal(DemoPersonas.Find(persona)!.Label, page.TextOf("[data-persona-label]"));
    }

    [Fact]
    public async Task The_response_headers_name_the_build_and_harden_the_browser()
    {
        var build = app.Service<BuildInfo>();
        using var client = app.CreateAppClient("bob");

        using var response = await client.GetAsync("/");

        Assert.Equal(build.Version, response.Headers.GetValues("X-App-Version").Single());
        Assert.Equal(build.GitShaShort, response.Headers.GetValues("X-App-Commit").Single());
        Assert.Equal("local", response.Headers.GetValues("X-App-Slot").Single());
        Assert.Equal("bob", response.Headers.GetValues(DemoPersonas.HeaderName).Single());
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("SAMEORIGIN", response.Headers.GetValues("X-Frame-Options").Single());
        Assert.Contains("script-src 'self'", response.Headers.GetValues("Content-Security-Policy").Single());
        Assert.False(response.Headers.Contains("Server"));
    }

    [Fact]
    public async Task No_page_needs_inline_script_or_inline_style_because_of_the_content_security_policy()
    {
        using var client = app.CreateAppClient();

        foreach (var (url, _) in Pages)
        {
            var page = await client.PageAsync(url);

            Assert.Empty(page.QuerySelectorAll("script:not([src])"));
            Assert.Empty(page.QuerySelectorAll("[style]"));
            Assert.Empty(page.QuerySelectorAll("[onclick], [onchange], [onsubmit], [onload]"));
        }
    }

    [Fact]
    public async Task The_dashboard_reports_the_numbers_of_the_data()
    {
        using var client = app.CreateAppClient();

        var page = await client.PageAsync("/");

        Assert.Equal("4", page.TextOf("[data-kpi=orders]"));
        Assert.Equal("$833.53", page.TextOf("[data-kpi=revenue]"));
        Assert.Equal("6", page.TextOf("[data-kpi=catalog]"));
        Assert.Equal("2 parts low or out of stock", page.TextOf("[data-kpi=catalog] + .kpi__note"));
        Assert.Equal(PricingInfo.Version, page.TextOf("[data-kpi=pricing]"));
    }

    [Fact]
    public async Task The_release_announcement_is_visible_with_version_and_commit_even_when_flags_are_off()
    {
        await using var factory = new OrderOpsFactory(new FactoryOptions { Flags = new TestFlags(Bulk: false, Express: false, DarkLaunch: false) });
        using var client = factory.CreateAppClient();
        var build = factory.Service<BuildInfo>();

        var page = await client.PageAsync("/");

        var banner = page.TextOf("[data-release-announcement]");
        Assert.Contains("Q4 Release Announcement", banner);
        Assert.Contains("v" + build.Version, banner);
        Assert.Contains(build.GitShaShort, banner);
    }

    [Fact]
    public async Task The_dashboard_counts_every_low_part_while_the_stock_watch_lists_only_the_first_few()
    {
        var parts = Enumerable.Range(1, 7).Select(n => $$"""
            { "id": "CAT-{{n:000}}", "sku": "LOW-{{n:000}}", "name": "Low part {{n}}", "category": "Valves", "description": "Fixture part below its reorder point.", "unitPrice": 10.00, "stockOnHand": {{n}}, "reorderPoint": 50, "leadTimeDays": 3, "imageFile": "catalog-placeholder.svg" }
            """);
        await using var factory = new OrderOpsFactory(new FactoryOptions { CatalogJson = $"[{string.Join(',', parts)}]" });
        using var client = factory.CreateAppClient();

        var page = await client.PageAsync("/");

        Assert.Equal("7", page.TextOf("[data-kpi=catalog]"));
        Assert.Equal("7 parts low or out of stock", page.TextOf("[data-kpi=catalog] + .kpi__note"));
        var watch = page.QuerySelectorAll("section.card").Single(card => card.QuerySelector("h2")?.TextContent == "Stock watch");
        Assert.Equal(5, watch.QuerySelectorAll("ul.stack li").Length);
    }

    [Fact]
    public async Task The_catalog_lists_every_part_with_its_stock_level()
    {
        using var client = app.CreateAppClient();

        var page = await client.PageAsync("/catalog");

        var skus = page.QuerySelectorAll("ul[data-product-grid] li.product").Select(item => item.GetAttribute("data-sku")!).ToArray();
        Assert.Equal(["BRG-204", "CTL-560", "PMP-330", "SNS-110", "VLV-615", "VLV-400"], skus);
        Assert.Contains("Out of stock", page.Find("li.product[data-sku=CTL-560]").TextContent);
    }

    [Fact]
    public async Task The_order_list_shows_every_order_newest_first_and_links_to_it()
    {
        using var client = app.CreateAppClient();

        var page = await client.PageAsync("/orders");

        var rows = page.QuerySelectorAll("table[data-orders-table] tr[data-order]").Select(row => row.GetAttribute("data-order")!).ToArray();
        Assert.Equal(["ORD-NW-2026-0104", "ORD-NW-2026-0103", "ORD-NW-2026-0102", "ORD-NW-2025-0101"], rows);
        Assert.Equal("/orders/ORD-NW-2026-0103", page.Find("tr[data-order=ORD-NW-2026-0103] a.mono").GetAttribute("href"));
    }

    [Fact]
    public async Task An_order_page_shows_the_stored_totals()
    {
        using var client = app.CreateAppClient();

        var page = await client.PageAsync("/orders/ORD-NW-2026-0103");

        Assert.Equal(
            ["$570.00", "$47.03", "$617.03"],
            new[] { "subtotal", "tax", "total" }.Select(name => page.TextOf($"[data-total={name}]")));
        Assert.Null(page.QuerySelector("[data-total=discount]"));
        Assert.Equal(2, page.QuerySelectorAll("[data-order-lines] tbody tr").Length);
    }

    [Theory]
    [InlineData("/orders/ORD-NW-2099-0001")]
    [InlineData("/orders/nonsense")]
    [InlineData("/catalog/NOPE-1")]
    [InlineData("/attachments/missing.pdf")]
    [InlineData("/attachments/missing.pdf/content")]
    [InlineData("/attachments/missing.pdf/download")]
    [InlineData("/no-such-page")]
    public async Task An_unknown_page_is_a_friendly_404_that_still_has_the_header_and_footer(string url)
    {
        using var client = app.CreateAppClient();

        using var response = await client.GetAsync(url);
        var page = await response.HtmlAsync();

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.NotNull(page.QuerySelector("[data-build=version]"));
        Assert.Equal(3, page.FlagBar().Count);
        Assert.DoesNotContain("   at ", page.Body!.TextContent);
    }
}
