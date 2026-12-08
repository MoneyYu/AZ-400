using System.Collections.Concurrent;
using System.Diagnostics;

namespace Northwind.OrderOps.IntegrationTests.Pages;

/// <summary><c>DarkLaunchRecommendations</c> must show up in telemetry only: no page, and no API answer, may change.</summary>
public class DarkLaunchTests
{
    private const string Flag = "DarkLaunchRecommendations";

    private static readonly string[] Pages =
    [
        "/",
        "/catalog",
        "/catalog/PMP-330",
        "/orders",
        "/orders/ORD-NW-2026-0103",
        "/orders/new",
    ];

    private static readonly string[] Apis = ["/api/catalog", "/api/orders", "/api/orders/ORD-NW-2026-0103"];

    private static OrderOpsFactory Create(bool darkLaunch) => new(new FactoryOptions { Flags = new TestFlags(DarkLaunch: darkLaunch) });

    [Fact]
    public async Task With_the_flag_on_the_dashboard_computes_the_ranking_and_counts_the_run()
    {
        await using var factory = Create(darkLaunch: true);
        using var client = factory.CreateAppClient("bob");
        using var runs = factory.Collect<long>("orderops.recommendations.shadow");
        using var candidates = factory.Collect<long>("orderops.recommendations.shadow.candidates");
        using var duration = factory.Collect<double>("orderops.recommendations.shadow.duration");

        await client.PageAsync("/");

        var run = Assert.Single(runs.GetMeasurementSnapshot());
        Assert.Equal(("dashboard", "bob", 1L), ((string)run.Tags["surface"]!, (string)run.Tags["persona"]!, run.Value));
        Assert.Equal(4L, Assert.Single(candidates.GetMeasurementSnapshot()).Value);
        Assert.True(Assert.Single(duration.GetMeasurementSnapshot()).Value >= 0);
    }

    [Theory]
    [InlineData("PMP-330", 1)]
    [InlineData("VLV-400", 3)]
    public async Task A_product_page_ranks_what_was_ordered_with_it_or_falls_back_to_the_best_sellers(string sku, int expected)
    {
        await using var factory = Create(darkLaunch: true);
        using var client = factory.CreateAppClient();
        using var runs = factory.Collect<long>("orderops.recommendations.shadow");
        using var candidates = factory.Collect<long>("orderops.recommendations.shadow.candidates");

        await client.PageAsync("/catalog/" + sku);

        Assert.Equal("catalog-details", Assert.Single(runs.GetMeasurementSnapshot()).Tags["surface"]);
        Assert.Equal(expected, Assert.Single(candidates.GetMeasurementSnapshot()).Value);
    }

    [Fact]
    public async Task The_other_pages_and_the_api_do_not_run_the_ranking()
    {
        await using var factory = Create(darkLaunch: true);
        using var client = factory.CreateAppClient();
        using var runs = factory.Collect<long>("orderops.recommendations.shadow");

        foreach (var page in Pages.Where(page => page is not ("/" or "/catalog/PMP-330")))
        {
            await client.PageAsync(page);
        }

        foreach (var api in Apis)
        {
            (await client.GetAsync(api)).Dispose();
        }

        Assert.Empty(runs.GetMeasurementSnapshot());
    }

    [Fact]
    public async Task With_the_flag_off_nothing_is_computed_and_the_evaluation_is_still_counted()
    {
        await using var factory = Create(darkLaunch: false);
        using var client = factory.CreateAppClient();
        using var runs = factory.Collect<long>("orderops.recommendations.shadow");
        using var candidates = factory.Collect<long>("orderops.recommendations.shadow.candidates");
        using var evaluations = factory.Collect<long>("orderops.feature.evaluations");

        await client.PageAsync("/");
        await client.PageAsync("/catalog/PMP-330");

        Assert.Empty(runs.GetMeasurementSnapshot());
        Assert.Empty(candidates.GetMeasurementSnapshot());
        var evaluated = evaluations.GetMeasurementSnapshot().Where(m => (string)m.Tags["feature"]! == Flag).ToList();
        Assert.Equal(2, evaluated.Count);
        Assert.All(evaluated, m => Assert.Equal(false, m.Tags["enabled"]));
    }

    [Fact]
    public async Task Turning_the_flag_on_while_the_app_runs_starts_the_counting()
    {
        await using var factory = Create(darkLaunch: false);
        using var client = factory.CreateAppClient();
        using var runs = factory.Collect<long>("orderops.recommendations.shadow");
        var configuration = (IConfigurationRoot)factory.Service<IConfiguration>();

        await client.PageAsync("/");
        configuration["feature_management:feature_flags:2:enabled"] = "true";
        configuration.Reload();
        await client.PageAsync("/");
        await client.PageAsync("/");

        Assert.Equal(2, runs.GetMeasurementSnapshot().Count);
    }

    [Fact]
    public async Task Every_page_is_identical_with_the_flag_on_and_off_apart_from_its_own_chip()
    {
        await using var on = Create(darkLaunch: true);
        await using var off = Create(darkLaunch: false);
        using var onClient = on.CreateAppClient("alice");
        using var offClient = off.CreateAppClient("alice");

        foreach (var url in Pages)
        {
            var withFlag = await onClient.PageAsync(url);
            var withoutFlag = await offClient.PageAsync(url);

            Assert.True(withFlag.BodyWithoutFlagBars() == withoutFlag.BodyWithoutFlagBars(), $"{url} differs with the flag on.");
            Assert.True(withFlag.FlagBar()[Flag], $"{url}: the chip should be on.");
            Assert.False(withoutFlag.FlagBar()[Flag], $"{url}: the chip should be off.");
            Assert.Equal(
                withFlag.FlagBar().Where(chip => chip.Key != Flag).OrderBy(chip => chip.Key),
                withoutFlag.FlagBar().Where(chip => chip.Key != Flag).OrderBy(chip => chip.Key));
        }
    }

    [Fact]
    public async Task Every_api_answer_is_identical_with_the_flag_on_and_off()
    {
        await using var on = Create(darkLaunch: true);
        await using var off = Create(darkLaunch: false);
        using var onClient = on.CreateAppClient();
        using var offClient = off.CreateAppClient();

        foreach (var url in Apis)
        {
            using var withFlag = await onClient.GetAsync(url);
            using var withoutFlag = await offClient.GetAsync(url);

            Assert.Equal(await withoutFlag.Content.ReadAsStringAsync(), await withFlag.Content.ReadAsStringAsync());
        }
    }

    [Fact]
    public async Task The_ranking_leaves_a_span_in_the_trace_of_the_request()
    {
        await using var factory = Create(darkLaunch: true);
        using var client = factory.CreateAppClient();
        var traceId = ActivityTraceId.CreateRandom();
        var spans = new ConcurrentBag<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = _ => true,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity =>
            {
                if (activity.TraceId == traceId)
                {
                    spans.Add(activity);
                }
            },
        };
        ActivitySource.AddActivityListener(listener);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/");
        request.Headers.Add("traceparent", $"00-{traceId}-{ActivitySpanId.CreateRandom()}-01");
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var shadow = Assert.Single(spans, span => span.OperationName == "recommendations.shadow");
        Assert.Equal("dashboard", shadow.GetTagItem("orderops.recommendations.surface"));
        Assert.Equal(4, shadow.GetTagItem("orderops.recommendations.candidates"));
    }
}
