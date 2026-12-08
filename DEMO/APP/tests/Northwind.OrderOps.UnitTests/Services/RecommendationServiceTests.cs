using Northwind.OrderOps.UnitTests.Support;

namespace Northwind.OrderOps.UnitTests.Services;

public class RecommendationServiceTests
{
    private static Order OrderOf(string id, string status, params (string Sku, int Quantity)[] lines) =>
        Sample.ExistingOrder(id, "2026-01-10", status: status, lines: [.. lines.Select(line => new OrderLine(line.Sku, line.Quantity, 10m, line.Quantity * 10m))]);

    private static Order[] History() =>
    [
        OrderOf("ORD-NW-2026-0001", OrderStatuses.Delivered, ("VLV-400", 10), ("SNS-110", 2)),
        OrderOf("ORD-NW-2026-0002", OrderStatuses.Shipped, ("VLV-400", 5), ("SNS-110", 1), ("BRG-204", 4)),
        OrderOf("ORD-NW-2026-0003", OrderStatuses.Pending, ("VLV-400", 1), ("BRG-204", 1)),
        OrderOf("ORD-NW-2026-0004", OrderStatuses.Cancelled, ("VLV-400", 99), ("CTL-560", 99)),
    ];

    [Fact]
    public void The_index_counts_units_and_distinct_orders_together_and_ignores_cancelled_orders()
    {
        var index = RecommendationService.BuildIndex(History());

        Assert.Equal(new Dictionary<string, int> { ["VLV-400"] = 16, ["SNS-110"] = 3, ["BRG-204"] = 5 }, index.Popularity);
        Assert.Equal(new Dictionary<string, int> { ["SNS-110"] = 2, ["BRG-204"] = 2 }, index.CoPurchases["VLV-400"]);
        Assert.Equal(new Dictionary<string, int> { ["VLV-400"] = 2, ["BRG-204"] = 1 }, index.CoPurchases["SNS-110"]);
        Assert.DoesNotContain("CTL-560", index.Popularity.Keys);
    }

    [Fact]
    public void A_sku_ordered_twice_on_one_order_counts_once_as_a_pair()
    {
        var index = RecommendationService.BuildIndex([OrderOf("ORD-NW-2026-0001", OrderStatuses.Shipped, ("VLV-400", 1), ("VLV-400", 1), ("SNS-110", 1))]);

        Assert.Equal(1, index.CoPurchases["VLV-400"]["SNS-110"]);
        Assert.Equal(2, index.Popularity["VLV-400"]);
    }

    [Fact]
    public void Items_bought_together_come_first_and_ties_are_broken_by_sku()
    {
        var index = RecommendationService.BuildIndex(History());

        Assert.Equal(["BRG-204", "SNS-110"], RecommendationService.Rank(index, "VLV-400", 4));
        Assert.Equal(["VLV-400", "BRG-204"], RecommendationService.Rank(index, "sns-110", 4));
        Assert.Equal(["BRG-204"], RecommendationService.Rank(index, "VLV-400", 1));
    }

    [Fact]
    public void Without_a_focus_or_with_nothing_bought_together_the_best_sellers_are_used_and_the_focus_is_left_out()
    {
        var index = RecommendationService.BuildIndex([.. History(), OrderOf("ORD-NW-2026-0005", OrderStatuses.Shipped, ("CTL-560", 1))]);

        Assert.Equal(["VLV-400", "BRG-204", "SNS-110", "CTL-560"], RecommendationService.Rank(index, null, 4));
        Assert.Equal(["VLV-400", "BRG-204", "SNS-110"], RecommendationService.Rank(index, "CTL-560", 4));
        Assert.Equal(["VLV-400", "BRG-204"], RecommendationService.Rank(index, "NOPE-1", 2));
        Assert.Empty(RecommendationService.Rank(RecommendationService.BuildIndex([]), "VLV-400", 4));
    }

    [Fact]
    public async Task With_the_flag_on_a_shadow_run_is_counted_per_surface_and_persona_and_nothing_is_returned()
    {
        using var app = TestApp.Create(new TestFlags(DarkLaunch: true), orders: History());
        using var runs = app.Collect<long>("orderops.recommendations.shadow");
        using var candidates = app.Collect<long>("orderops.recommendations.shadow.candidates");

        using var scope = app.As("bob");
        await scope.Recommendations.ShadowAsync("catalog.details", "VLV-400");

        var run = Assert.Single(runs.GetMeasurementSnapshot());
        Assert.Equal(1, run.Value);
        Assert.Equal(("catalog.details", "bob"), (run.Tags["surface"], run.Tags["persona"]));
        Assert.Equal(2, Assert.Single(candidates.GetMeasurementSnapshot()).Value);
    }

    [Fact]
    public async Task With_the_flag_off_nothing_is_computed_or_counted_except_the_flag_evaluation()
    {
        using var app = TestApp.Create(new TestFlags(DarkLaunch: false), orders: History());
        using var runs = app.Collect<long>("orderops.recommendations.shadow");
        using var evaluations = app.Collect<long>("orderops.feature.evaluations");

        using var scope = app.As("alice");
        await scope.Recommendations.ShadowAsync("home", null);

        Assert.Empty(runs.GetMeasurementSnapshot());
        var evaluation = Assert.Single(evaluations.GetMeasurementSnapshot());
        Assert.Equal((FeatureNames.DarkLaunchRecommendations, false), (evaluation.Tags["feature"], evaluation.Tags["enabled"]));
    }
}
