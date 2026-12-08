using System.Text.RegularExpressions;

namespace Northwind.OrderOps.IntegrationTests.Api;

public class InfoAndHealthTests(OrderOpsFactory app) : IClassFixture<OrderOpsFactory>
{
    [Fact]
    public async Task Info_is_the_contract_the_deployment_scripts_read()
    {
        using var client = app.CreateAppClient();

        using var response = await client.GetAsync("/api/info");
        var info = await response.JsonAsync();
        var build = app.Service<BuildInfo>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Matches(@"^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$", info.GetProperty("version").GetString());
        Assert.Equal(build.Version, info.GetProperty("version").GetString());
        Assert.Equal(build.GitSha, info.GetProperty("gitSha").GetString());
        Assert.Equal(build.GitSha, info.GetProperty("commitSha").GetString());
        Assert.Equal(build.GitSha, info.GetProperty("sha").GetString());
        Assert.Equal(build.GitShaShort, info.GetProperty("gitShaShort").GetString());
        Assert.Equal("local", info.GetProperty("slot").GetString());
        Assert.Equal("local", info.GetProperty("slotRole").GetString());
        Assert.Equal("Development", info.GetProperty("environment").GetString());
        Assert.Equal(Northwind.Pricing.PricingInfo.Version, info.GetProperty("pricing").GetProperty("version").GetString());
        Assert.Equal("local", info.GetProperty("mode").GetProperty("storage").GetString());
        Assert.False(info.GetProperty("mode").GetProperty("appConfiguration").GetBoolean());
        Assert.False(info.GetProperty("mode").GetProperty("azureMonitor").GetBoolean());
        Assert.True(info.GetProperty("diagnostics").GetProperty("enabled").GetBoolean());
    }

    [Fact]
    public async Task Info_lists_the_three_flags_for_the_persona_of_the_caller()
    {
        var states = new Dictionary<string, bool>();
        foreach (var persona in new[] { "alice", "bob", "beta" })
        {
            using var client = app.CreateAppClient(persona);
            var info = await (await client.GetAsync("/api/info")).JsonAsync();

            Assert.Equal(persona, info.GetProperty("persona").GetProperty("id").GetString());
            var features = info.GetProperty("features");
            Assert.Equal(["BulkDiscountCalculator", "DarkLaunchRecommendations", "ExpressCheckoutUI"], features.EnumerateObject().Select(flag => flag.Name).Order(StringComparer.Ordinal));
            states[persona] = features.GetProperty("ExpressCheckoutUI").GetBoolean();
        }

        Assert.Equal(new Dictionary<string, bool> { ["alice"] = true, ["bob"] = false, ["beta"] = true }, states);
    }

    [Fact]
    public async Task The_slot_role_setting_is_what_the_info_endpoint_the_headers_and_the_footer_say()
    {
        await using var canary = new OrderOpsFactory(new FactoryOptions { Settings = new Dictionary<string, string?> { ["App:SlotRole"] = "Canary" } });
        using var client = canary.CreateAppClient();

        using var info = await client.GetAsync("/api/info");
        using var home = await client.GetAsync("/");

        Assert.Equal("canary", (await info.JsonAsync()).GetProperty("slot").GetString());
        Assert.Equal("canary", home.Headers.GetValues("X-App-Slot").Single());
        Assert.Equal(canary.Service<BuildInfo>().Version, home.Headers.GetValues("X-App-Version").Single());
        var page = await home.HtmlAsync();
        Assert.Equal("slot: canary", page.TextOf("[data-build=slot]"));
        Assert.Equal("slot canary", page.TextOf("[data-footer=slot]"));
    }

    [Fact]
    public async Task Liveness_always_answers_and_names_no_checks()
    {
        using var client = app.CreateAppClient();

        using var response = await client.GetAsync("/health/live");
        var body = await response.JsonAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", body.GetProperty("status").GetString());
        Assert.Equal(0, body.GetProperty("checks").GetArrayLength());
    }

    [Fact]
    public async Task Readiness_reports_the_storage_and_the_catalog_and_the_version_of_the_build()
    {
        using var client = app.CreateAppClient();

        using var response = await client.GetAsync("/health/ready");
        var body = await response.JsonAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", body.GetProperty("status").GetString());
        Assert.Equal(app.Service<BuildInfo>().Version, body.GetProperty("version").GetString());
        var checks = body.GetProperty("checks").EnumerateArray().ToDictionary(check => check.GetProperty("name").GetString()!, check => check.GetProperty("status").GetString());
        Assert.Equal(new Dictionary<string, string?> { ["storage"] = "Healthy", ["catalog"] = "Healthy" }, checks);
        Assert.Equal(6, body.GetProperty("checks").EnumerateArray().Single(check => check.GetProperty("name").GetString() == "catalog").GetProperty("data").GetProperty("items").GetInt32());
    }

    [Fact]
    public async Task A_broken_storage_setting_makes_the_app_unready_but_keeps_it_alive()
    {
        await using var broken = new OrderOpsFactory(new FactoryOptions { Settings = new Dictionary<string, string?> { ["OrderOps:Mode"] = "Azure" } });
        using var client = broken.CreateAppClient();

        using var ready = await client.GetAsync("/health/ready");
        using var live = await client.GetAsync("/health/live");
        var body = await ready.JsonAsync();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
        Assert.Equal("Unhealthy", body.GetProperty("status").GetString());
        Assert.Contains("OrderOps:Storage:ConnectionString", body.GetProperty("checks").EnumerateArray().Single(check => check.GetProperty("name").GetString() == "storage").GetProperty("description").GetString());
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
    }

    [Fact]
    public async Task An_empty_catalog_is_degraded_not_down()
    {
        await using var empty = new OrderOpsFactory(new FactoryOptions { CatalogJson = "[]" });
        using var client = empty.CreateAppClient();

        using var response = await client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Degraded", (await response.JsonAsync()).GetProperty("status").GetString());
    }

    [Fact]
    public async Task Every_response_carries_the_security_headers_and_the_pages_a_content_security_policy_without_inline_script()
    {
        using var client = app.CreateAppClient();

        using var page = await client.GetAsync("/");
        using var api = await client.GetAsync("/api/info");

        foreach (var response in new[] { page, api })
        {
            Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
            Assert.Equal("strict-origin-when-cross-origin", response.Headers.GetValues("Referrer-Policy").Single());
            Assert.Equal("SAMEORIGIN", response.Headers.GetValues("X-Frame-Options").Single());
            Assert.False(response.Headers.Contains("Server"));
        }

        var policy = page.Headers.GetValues("Content-Security-Policy").Single();
        Assert.DoesNotMatch(new Regex("script-src[^;]*'unsafe-inline'"), policy);
        Assert.False(api.Headers.Contains("Content-Security-Policy"));
    }
}
