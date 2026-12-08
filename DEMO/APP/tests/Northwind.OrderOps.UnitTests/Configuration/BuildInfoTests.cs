using Northwind.OrderOps.UnitTests.Support;
using Northwind.Pricing;

namespace Northwind.OrderOps.UnitTests.Configuration;

public class BuildInfoTests
{
    private static IConfiguration Config(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.Select(value => new KeyValuePair<string, string?>(value.Key, value.Value))).Build();

    [Fact]
    public void The_version_is_semver_without_build_metadata_and_the_commit_comes_from_the_stamp()
    {
        var info = BuildInfo.Create(Config(), "Production", new StampedAssembly("1.4.0-rc.1+0123456789abcdef0123456789abcdef01234567"));

        Assert.Equal("1.4.0-rc.1", info.Version);
        Assert.Equal("1.4.0-rc.1+0123456789abcdef0123456789abcdef01234567", info.InformationalVersion);
        Assert.Equal("0123456789abcdef0123456789abcdef01234567", info.GitSha);
        Assert.Equal("0123456", info.GitShaShort);
        Assert.Equal("Production", info.Environment);
    }

    [Fact]
    public void An_unstamped_build_takes_the_commit_from_the_first_configured_source_that_is_known()
    {
        var assembly = new StampedAssembly("1.0.0");

        Assert.Equal("from-app", BuildInfo.Create(Config(("App:CommitSha", "from-app"), ("GITHUB_SHA", "from-github")), "Test", assembly).GitSha);
        Assert.Equal("from-github", BuildInfo.Create(Config(("App:CommitSha", "unknown"), ("GITHUB_SHA", "from-github")), "Test", assembly).GitSha);
        Assert.Equal("from-ado", BuildInfo.Create(Config(("App:CommitSha", " "), ("BUILD_SOURCEVERSION", "from-ado")), "Test", assembly).GitSha);
        Assert.Equal("unknown", BuildInfo.Create(Config(), "Test", assembly).GitSha);
    }

    [Fact]
    public void A_stamped_commit_beats_the_configured_one()
    {
        var info = BuildInfo.Create(Config(("App:CommitSha", "from-app")), "Test", new StampedAssembly("2.0.0+stamped1"));

        Assert.Equal("stamped1", info.GitSha);
    }

    [Fact]
    public void A_stamp_of_unknown_is_not_a_commit()
    {
        var info = BuildInfo.Create(Config(("GITHUB_SHA", "from-github")), "Test", new StampedAssembly("2.0.0+unknown"));

        Assert.Equal("from-github", info.GitSha);
        Assert.Equal("2.0.0", info.Version);
    }

    [Fact]
    public void Without_an_informational_version_the_assembly_version_is_used()
    {
        var info = BuildInfo.Create(Config(), "Test", new StampedAssembly(informationalVersion: null));

        Assert.Equal("9.8.7", info.Version);
        Assert.Equal("9.8.7", info.InformationalVersion);
    }

    [Theory]
    [InlineData("Canary", null, "canary")]
    [InlineData(null, "Staging", "staging")]
    [InlineData("production", "staging", "production")]
    [InlineData("unknown", "staging", "staging")]
    [InlineData(null, null, "local")]
    public void The_slot_comes_from_the_deployment_setting_then_from_app_service_and_defaults_to_local(string? slotRole, string? websiteSlot, string expected)
    {
        var values = new List<(string, string)>();
        if (slotRole is not null)
        {
            values.Add(("App:SlotRole", slotRole));
        }

        if (websiteSlot is not null)
        {
            values.Add(("WEBSITE_SLOT_NAME", websiteSlot));
        }

        Assert.Equal(expected, BuildInfo.Create(Config([.. values]), "Test", new StampedAssembly("1.0.0")).Slot);
    }

    [Fact]
    public void The_demo_label_is_display_only_and_never_replaces_the_version()
    {
        var info = BuildInfo.Create(Config(("Demo:Version", "v2-blue")), "Test", new StampedAssembly("1.3.0+abc1234"));

        Assert.Equal("v2-blue", info.DemoLabel);
        Assert.Equal("1.3.0", info.Version);
        Assert.Null(BuildInfo.Create(Config(("Demo:Version", "  ")), "Test", new StampedAssembly("1.3.0")).DemoLabel);
    }

    [Fact]
    public void The_pricing_build_is_reported_as_project_reference_unless_the_package_switch_stamped_otherwise()
    {
        Assert.Equal("Project reference", BuildInfo.Create(Config(), "Test", new StampedAssembly("1.0.0")).PricingSource);

        var packaged = BuildInfo.Create(Config(), "Test", new StampedAssembly("1.0.0", pricingSource: "NuGet package 1.2.0"));
        Assert.Equal("NuGet package 1.2.0", packaged.PricingSource);
        Assert.Equal(PricingInfo.Version, packaged.PricingVersion);
    }

    [Fact]
    public void A_short_commit_is_shown_as_it_is()
    {
        Assert.Equal("abc", BuildInfo.Create(Config(("App:CommitSha", "abc")), "Test", new StampedAssembly("1.0.0")).GitShaShort);
    }
}
