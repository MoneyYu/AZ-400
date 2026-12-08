using Northwind.OrderOps.UnitTests.Support;

namespace Northwind.OrderOps.UnitTests.Features;

public class FeatureTargetingTests
{
    private static async Task<Dictionary<string, bool>> ByPersonaAsync(TestApp app, string feature)
    {
        var result = new Dictionary<string, bool>();
        foreach (var persona in DemoPersonas.All)
        {
            using var scope = app.As(persona.Id);
            result[persona.Id] = await scope.Gate.IsEnabledAsync(feature);
        }

        return result;
    }

    [Fact]
    public async Task A_fifty_percent_rollout_puts_alice_and_bob_in_different_buckets()
    {
        using var app = TestApp.Create(new TestFlags(ExpressPercentage: 50));

        var express = await ByPersonaAsync(app, FeatureNames.ExpressCheckoutUI);

        Assert.True(express["alice"]);
        Assert.False(express["bob"]);
        Assert.True(express["beta"]);
    }

    [Theory]
    [InlineData(0, false, false, true)]
    [InlineData(100, true, true, true)]
    public async Task The_beta_persona_is_targeted_whatever_the_rollout_percentage(int percentage, bool alice, bool bob, bool beta)
    {
        using var app = TestApp.Create(new TestFlags(ExpressPercentage: percentage));

        var express = await ByPersonaAsync(app, FeatureNames.ExpressCheckoutUI);

        Assert.Equal((alice, bob, beta), (express["alice"], express["bob"], express["beta"]));
    }

    [Fact]
    public async Task A_disabled_flag_is_off_for_everybody_including_beta()
    {
        using var app = TestApp.Create(new TestFlags(Express: false));

        var express = await ByPersonaAsync(app, FeatureNames.ExpressCheckoutUI);

        Assert.All(express.Values, Assert.False);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_flag_without_filters_is_the_same_for_every_persona(bool enabled)
    {
        using var app = TestApp.Create(new TestFlags(Bulk: enabled, DarkLaunch: enabled));

        Assert.All((await ByPersonaAsync(app, FeatureNames.BulkDiscountCalculator)).Values, value => Assert.Equal(enabled, value));
        Assert.All((await ByPersonaAsync(app, FeatureNames.DarkLaunchRecommendations)).Values, value => Assert.Equal(enabled, value));
    }

    [Fact]
    public async Task A_flag_flipped_in_configuration_applies_to_the_next_request_without_a_restart()
    {
        using var app = TestApp.Create(new TestFlags(Bulk: false));

        using (var before = app.As("alice"))
        {
            Assert.False(await before.Gate.IsEnabledAsync(FeatureNames.BulkDiscountCalculator));
        }

        app.Configuration["feature_management:feature_flags:0:enabled"] = "true";
        app.Configuration.Reload();

        using var after = app.As("alice");
        Assert.True(await after.Gate.IsEnabledAsync(FeatureNames.BulkDiscountCalculator));
    }

    [Fact]
    public async Task The_snapshot_reports_every_flag_for_the_current_persona()
    {
        using var app = TestApp.Create(new TestFlags(Bulk: true));

        using var bob = app.As("bob");
        var states = await bob.Gate.SnapshotAsync();

        Assert.Equal("bob", states.Persona.Id);
        Assert.True(states.BulkDiscount);
        Assert.False(states.Express);
        Assert.True(states.DarkLaunch);
        Assert.False(states.IsEnabled("NotAFlag"));
    }

    [Fact]
    public async Task The_matrix_evaluates_the_real_targeting_filter_for_all_personas()
    {
        using var app = TestApp.Create();
        using var scope = app.As("alice");

        var matrix = await scope.Gate.MatrixAsync();

        Assert.Equal(FeatureNames.All, matrix.Select(row => row.Info.Name));

        var express = matrix.Single(row => row.Info.Name == FeatureNames.ExpressCheckoutUI);
        Assert.Equal(["alice", "bob", "beta"], express.Cells.Select(cell => cell.Persona.Id));
        Assert.Equal([true, false, true], express.Cells.Select(cell => cell.Enabled));
        Assert.True(express.Rollout.IsTargeted);
        Assert.Equal(50, express.Rollout.DefaultPercentage);
        Assert.Equal(["beta"], express.Rollout.Users);
        Assert.Equal(["Beta (100%)"], express.Rollout.Groups);

        var bulk = matrix.Single(row => row.Info.Name == FeatureNames.BulkDiscountCalculator);
        Assert.False(bulk.Rollout.IsTargeted);
        Assert.All(bulk.Cells, cell => Assert.False(cell.Enabled));
    }

    [Fact]
    public async Task Using_a_flag_leaves_a_metric_and_a_structured_log_asking_does_not()
    {
        using var app = TestApp.Create(new TestFlags(Bulk: true));
        using var evaluations = app.Collect<long>("orderops.feature.evaluations");
        using var bob = app.As("bob");

        Assert.True(await bob.Gate.IsEnabledAsync(FeatureNames.BulkDiscountCalculator));
        Assert.Empty(evaluations.GetMeasurementSnapshot());

        Assert.True(await bob.Gate.UseAsync(FeatureNames.BulkDiscountCalculator));
        Assert.False(await bob.Gate.UseAsync(FeatureNames.ExpressCheckoutUI));

        var measurements = evaluations.GetMeasurementSnapshot();
        Assert.Equal(2, measurements.Count);
        Assert.Equal(FeatureNames.BulkDiscountCalculator, measurements[0].Tags["feature"]);
        Assert.Equal(true, measurements[0].Tags["enabled"]);
        Assert.Equal("bob", measurements[0].Tags["persona"]);
        Assert.Equal(false, measurements[1].Tags["enabled"]);

        var log = Assert.Single(app.Logs.GetSnapshot(), record => record.Message.StartsWith("Feature flag " + FeatureNames.BulkDiscountCalculator, StringComparison.Ordinal));
        Assert.Contains(new KeyValuePair<string, string?>("feature", FeatureNames.BulkDiscountCalculator), log.StructuredState!);
        Assert.Contains(new KeyValuePair<string, string?>("persona", "bob"), log.StructuredState!);
    }
}
