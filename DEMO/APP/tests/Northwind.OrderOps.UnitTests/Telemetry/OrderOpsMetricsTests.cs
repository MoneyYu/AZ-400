using Northwind.OrderOps.UnitTests.Support;
using Northwind.OrderOps.Web.Telemetry;

namespace Northwind.OrderOps.UnitTests.Telemetry;

public class OrderOpsMetricsTests
{
    private static (TestApp App, OrderOpsMetrics Metrics) Create()
    {
        var app = TestApp.Create(settings: new Dictionary<string, string?> { ["App:SlotRole"] = "Canary" });
        return (app, app.Services.GetRequiredService<OrderOpsMetrics>());
    }

    [Fact]
    public void Every_instrument_carries_the_slot_version_and_commit_of_this_build()
    {
        var (app, metrics) = Create();
        using (app)
        {
            var build = app.Services.GetRequiredService<BuildInfo>();
            using var orders = app.Collect<long>("orderops.orders.created");
            using var traffic = app.Collect<long>("orderops.traffic.requests");
            using var features = app.Collect<long>("orderops.feature.evaluations");
            using var shadow = app.Collect<long>("orderops.recommendations.shadow");
            using var faults = app.Collect<long>("orderops.faults.simulated");
            using var uploads = app.Collect<long>("orderops.attachments.uploaded");

            metrics.OrderCreated("alice", true, 1104.15m, 180m);
            metrics.Request("/api/orders", "POST", 201, "alice");
            metrics.FeatureEvaluated("BulkDiscountCalculator", true, "alice");
            metrics.ShadowRecommendation("home", "alice", 3, 1.5);
            metrics.FaultSimulated("error", 503);
            metrics.AttachmentUploaded("application/pdf");

            var all = new[] { orders, traffic, features, shadow, faults, uploads }.Select(collector => Assert.Single(collector.GetMeasurementSnapshot()).Tags);
            Assert.All(all, tags =>
            {
                Assert.Equal("canary", tags["slot"]);
                Assert.Equal(build.Version, tags["version"]);
                Assert.Equal(build.GitShaShort, tags["gitSha"]);
                Assert.True(((string)tags["gitSha"]!).Length <= 7);
            });
        }
    }

    [Fact]
    public void An_order_is_counted_and_its_value_and_discount_are_recorded_by_persona_and_bulk_flag()
    {
        var (app, metrics) = Create();
        using (app)
        {
            using var count = app.Collect<long>("orderops.orders.created");
            using var value = app.Collect<double>("orderops.orders.value");
            using var discount = app.Collect<double>("orderops.orders.discount");

            metrics.OrderCreated("alice", true, 1104.15m, 180m);
            metrics.OrderCreated("bob", false, 1299m, 0m);

            var counted = count.GetMeasurementSnapshot();
            Assert.Equal([("alice", true), ("bob", false)], counted.Select(measurement => ((string)measurement.Tags["persona"]!, (bool)measurement.Tags["bulk_discount"]!)));
            Assert.Equal([1104.15, 1299.0], value.GetMeasurementSnapshot().Select(measurement => measurement.Value));
            Assert.Equal([180.0, 0.0], discount.GetMeasurementSnapshot().Select(measurement => measurement.Value));
        }
    }

    [Theory]
    [InlineData(200, "2xx")]
    [InlineData(302, "3xx")]
    [InlineData(404, "4xx")]
    [InlineData(503, "5xx")]
    public void Requests_are_counted_by_route_method_persona_and_status_class(int status, string statusClass)
    {
        var (app, metrics) = Create();
        using (app)
        {
            using var traffic = app.Collect<long>("orderops.traffic.requests");

            metrics.Request("/catalog/{sku}", "GET", status, "beta");

            var tags = Assert.Single(traffic.GetMeasurementSnapshot()).Tags;
            Assert.Equal(("/catalog/{sku}", "GET", statusClass, "beta"), (tags["route"], tags["method"], tags["status_class"], tags["persona"]));
        }
    }

    [Fact]
    public void A_shadow_recommendation_run_records_its_count_candidates_and_duration_with_the_same_tags()
    {
        var (app, metrics) = Create();
        using (app)
        {
            using var runs = app.Collect<long>("orderops.recommendations.shadow");
            using var candidates = app.Collect<long>("orderops.recommendations.shadow.candidates");
            using var duration = app.Collect<double>("orderops.recommendations.shadow.duration");

            metrics.ShadowRecommendation("catalog.details", "bob", 4, 12.5);

            Assert.Equal(1, Assert.Single(runs.GetMeasurementSnapshot()).Value);
            Assert.Equal(4, Assert.Single(candidates.GetMeasurementSnapshot()).Value);
            var timed = Assert.Single(duration.GetMeasurementSnapshot());
            Assert.Equal(12.5, timed.Value);
            Assert.Equal(("catalog.details", "bob"), (timed.Tags["surface"], timed.Tags["persona"]));
        }
    }

    [Fact]
    public void Faults_and_uploads_are_counted_with_their_dimensions()
    {
        var (app, metrics) = Create();
        using (app)
        {
            using var faults = app.Collect<long>("orderops.faults.simulated");
            using var uploads = app.Collect<long>("orderops.attachments.uploaded");

            metrics.FaultSimulated("exception", 500);
            metrics.AttachmentUploaded("image/png");

            var fault = Assert.Single(faults.GetMeasurementSnapshot()).Tags;
            Assert.Equal(("exception", 500), (fault["kind"], fault["status_code"]));
            Assert.Equal("image/png", Assert.Single(uploads.GetMeasurementSnapshot()).Tags["content_type"]);
        }
    }
}
