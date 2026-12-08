using System.Reflection;

namespace Northwind.Pricing.Tests;

public class PricingVersionTests
{
    [Theory]
    [InlineData("1.0.0", 1, 0, 0, null, null)]
    [InlineData("0.0.1", 0, 0, 1, null, null)]
    [InlineData("12.34.56", 12, 34, 56, null, null)]
    [InlineData("1.1.0-beta.1", 1, 1, 0, "beta.1", null)]
    [InlineData("1.1.0-rc.1+build.5", 1, 1, 0, "rc.1", "build.5")]
    [InlineData("1.0.0+171db3fe3ab7572d56b1fe84f9e25781dea7cd45", 1, 0, 0, null, "171db3fe3ab7572d56b1fe84f9e25781dea7cd45")]
    [InlineData("  2.0.0-alpha  ", 2, 0, 0, "alpha", null)]
    public void Valid_semver_is_parsed(string text, int major, int minor, int patch, string? preRelease, string? build)
    {
        Assert.True(PricingVersion.TryParse(text, out var version));

        Assert.Equal(new PricingVersion(major, minor, patch, preRelease, build), version);
        Assert.Equal(preRelease is not null, version!.IsPrerelease);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("1")]
    [InlineData("1.0")]
    [InlineData("1.0.0.0")]
    [InlineData("v1.0.0")]
    [InlineData("01.0.0")]
    [InlineData("1.0.0-")]
    [InlineData("1.0.0+")]
    [InlineData("1.0.0-01")]
    [InlineData("1.0.0-beta..1")]
    [InlineData("1.0.0 beta")]
    [InlineData("99999999999.0.0")]
    public void Anything_that_is_not_semver_is_rejected(string? text)
    {
        Assert.False(PricingVersion.TryParse(text, out var version));
        Assert.Null(version);
    }

    [Theory]
    [InlineData("1.1.0", "1.1.0", "1.1.0")]
    [InlineData("1.1.0-beta.1", "1.1.0-beta.1", "1.1.0-beta.1")]
    [InlineData("1.1.0+abc1234", "1.1.0", "1.1.0+abc1234")]
    [InlineData("1.1.0-rc.2+abc1234", "1.1.0-rc.2", "1.1.0-rc.2+abc1234")]
    public void Version_drops_build_metadata_and_ToString_keeps_it(string text, string version, string full)
    {
        Assert.True(PricingVersion.TryParse(text, out var parsed));

        Assert.Equal(version, parsed!.Version);
        Assert.Equal(full, parsed.ToString());
    }
}

public class PricingInfoTests
{
    [Fact]
    public void Current_is_the_informational_version_of_the_loaded_assembly()
    {
        var informational = typeof(PricingQuote).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!
            .InformationalVersion;

        Assert.True(PricingVersion.TryParse(informational, out var parsed));
        Assert.Equal(parsed, PricingInfo.Current);
        Assert.Equal(informational.Split('+')[0], PricingInfo.Version);
        Assert.Equal(informational, PricingInfo.InformationalVersion);
    }

    [Fact]
    public void Package_id_matches_the_nuget_package()
    {
        Assert.Equal("Northwind.Pricing", PricingInfo.PackageId);
        Assert.Equal("Northwind.Pricing", typeof(PricingInfo).Assembly.GetName().Name);
    }
}
