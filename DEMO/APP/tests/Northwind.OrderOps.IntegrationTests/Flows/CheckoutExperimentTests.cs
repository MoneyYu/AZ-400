using System.Text.RegularExpressions;
using AngleSharp.Dom;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Northwind.OrderOps.Web.Services;

namespace Northwind.OrderOps.IntegrationTests.Flows;

public class CheckoutExperimentTests
{
    private const string ClassicSession = "00000000000000000000000000000001";
    private const string ExpressSession = "00000000000000000000000000000004";
    private const string RunId = "q4-demo-01";

    private static readonly (string Name, string? Value)[] ClassicOrder =
    [
        ("CustomerName", "Cobalt Ridge Waterworks"),
        ("ContactName", "Marco Alvarez"),
        ("ContactEmail", "marco.alvarez@cobalt.example"),
        ("AddressLine1", "790 Clarifier Bend"),
        ("City", "Round Rock"),
        ("State", "TX"),
        ("PostalCode", "78665"),
        ("Country", "US"),
        ("Lines[0].Sku", "VLV-400"),
        ("Lines[0].Quantity", "2"),
    ];

    private static OrderOpsFactory Active(TestFlags? flags = null) =>
        new(new FactoryOptions
        {
            Flags = flags ?? new TestFlags(Express: false),
            Settings = new Dictionary<string, string?> { ["CheckoutExperiment:Enabled"] = "true" },
        });

    private static HttpClient Session(OrderOpsFactory factory, string session, string persona = "alice")
    {
        var client = factory.CreateAppClient(persona);
        var protector = factory.Service<IDataProtectionProvider>().CreateProtector(CheckoutExperiment.SessionProtectionPurpose);
        client.DefaultRequestHeaders.Add("Cookie", "nw_checkout_session=" + protector.Protect(session));
        return client;
    }

    private static JsonElement Variant(JsonElement summary, string name) =>
        summary.GetProperty("variants").EnumerateArray().Single(item => item.GetProperty("variant").GetString() == name);

    private static string PreviewLink(IParentNode page, string selector, string variant)
    {
        var href = page.Find(selector).GetAttribute("href")!;
        var query = QueryHelpers.ParseQuery(new Uri(new Uri("http://localhost"), href).Query);
        Assert.True(query.TryGetValue("variant", out var value), $"No preview variant in {href}.");
        Assert.Equal(variant, value.ToString());
        return href;
    }

    [Fact]
    public void Experiment_kql_averages_order_value_per_recorded_sample()
    {
        var kql = File.ReadAllText(Path.Combine(RepoPaths.AppRoot, "observability", "kql-queries.kql"));
        var start = kql.IndexOf("// 8. Checkout A/B", StringComparison.Ordinal);
        Assert.True(start >= 0, "The checkout A/B query was not found.");
        var query = kql[start..];

        var count = Regex.Match(query,
            """(?m)^\s*(?<sample>\w+)\s*=\s*sumif\s*\(\s*metricCount\s*,\s*name\s*==\s*"orderops\.experiment\.order\.value"\s*\)""");
        Assert.True(count.Success, "Order-value measurement samples are not counted.");
        var sample = count.Groups["sample"].Value;
        Assert.Matches($@"(?m)^\s*{Regex.Escape(sample)}\s*=\s*sumif\s*\(\s*{Regex.Escape(sample)}\s*,\s*conversionMeasurements\s*>\s*0\s*\)", query);

        var average = Regex.Match(query,
            """averageOrderValueUsd\s*=\s*iff\s*\(\s*(?<guard>\w+)\s*==\s*0\s*,\s*0(?:\.0)?\s*,\s*orderValueUsd\s*/\s*(?<divisor>\w+)\s*\)""");
        Assert.True(average.Success, "The average-order-value expression was not found.");
        Assert.Equal(sample, average.Groups["guard"].Value);
        Assert.Equal(sample, average.Groups["divisor"].Value);
        Assert.NotEqual("convertedSessions", average.Groups["divisor"].Value);
    }

    [Fact]
    public async Task Disabled_experiment_preserves_persona_flags_and_has_no_experiment_traffic()
    {
        await using var factory = new OrderOpsFactory();
        using var impressions = factory.Collect<long>("orderops.experiment.impressions");
        using var alice = factory.CreateAppClient("alice");
        using var bob = factory.CreateAppClient("bob");

        using var aliceResponse = await alice.GetAsync("/orders/new");
        var alicePage = await aliceResponse.HtmlAsync();
        var bobPage = await bob.PageAsync("/orders/new");
        using var summaryResponse = await alice.GetAsync("/api/experiments/summary");

        Assert.NotNull(alicePage.QuerySelector("form[data-order-form=express]"));
        Assert.NotNull(bobPage.QuerySelector("form[data-order-form=classic]"));
        Assert.False(aliceResponse.Headers.TryGetValues("Set-Cookie", out var cookies) && cookies.Any(cookie => cookie.StartsWith("nw_checkout_session=", StringComparison.Ordinal)));
        Assert.Equal(HttpStatusCode.OK, summaryResponse.StatusCode);
        var summary = await summaryResponse.JsonAsync();
        Assert.False(summary.GetProperty("enabled").GetBoolean());
        Assert.Equal(RunId, summary.GetProperty("runId").GetString());
        Assert.Equal(0, Variant(summary, "Classic").GetProperty("impressions").GetInt32());
        Assert.Equal(0, Variant(summary, "Express").GetProperty("impressions").GetInt32());
        Assert.Empty(impressions.GetMeasurementSnapshot());
    }

    [Fact]
    public async Task Preview_can_show_either_checkout_while_the_experiment_is_disabled_without_enrolling_a_session()
    {
        await using var factory = new OrderOpsFactory(new FactoryOptions { Flags = new TestFlags(Express: false) });
        using var impressions = factory.Collect<long>("orderops.experiment.impressions");
        using var conversions = factory.Collect<long>("orderops.experiment.conversions");
        using var client = factory.CreateAppClient("bob");

        var classic = await client.PageAsync("/orders/new?variant=A");
        var express = await client.PageAsync("/orders/new?variant=B");
        Assert.NotNull(classic.QuerySelector("form[data-order-form=classic]"));
        var quantity = express.Find("[data-grid-row][data-sku=VLV-400] [data-qty]").GetAttribute("name")!;
        using var placed = await client.SubmitAsync(express, "form[data-order-form=express]", (quantity, "2"));

        Assert.Equal(HttpStatusCode.Redirect, placed.StatusCode);
        var summary = await (await client.GetAsync("/api/experiments/summary")).JsonAsync();
        Assert.False(summary.GetProperty("enabled").GetBoolean());
        Assert.Equal(0, Variant(summary, "Express").GetProperty("conversions").GetInt32());
        Assert.Empty(impressions.GetMeasurementSnapshot());
        Assert.Empty(conversions.GetMeasurementSnapshot());
    }

    [Fact]
    public async Task A_generated_session_cookie_stays_stable_and_does_not_depend_on_the_persona()
    {
        await using var factory = Active();
        using var impressions = factory.Collect<long>("orderops.experiment.impressions");
        using var conversions = factory.Collect<long>("orderops.experiment.conversions");
        using var client = factory.CreateAppClient();

        using var firstResponse = await client.GetAsync("/orders/new?persona=alice");
        var first = await firstResponse.HtmlAsync();
        var cookie = Assert.Single(firstResponse.Headers.GetValues("Set-Cookie"), value => value.StartsWith("nw_checkout_session=", StringComparison.Ordinal));
        var protectedCookie = cookie.Split(';')[0].Split('=')[1];
        Assert.NotEmpty(protectedCookie);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", cookie, StringComparison.OrdinalIgnoreCase);
        var firstForm = first.Find("form[data-order-form]").GetAttribute("data-order-form");

        var later = await client.PageAsync("/orders/new?persona=bob");

        Assert.Equal(firstForm, later.Find("form[data-order-form]").GetAttribute("data-order-form"));
        HttpResponseMessage placed;
        if (firstForm == "classic")
        {
            using var reviewed = await client.SubmitAsync(later, "form[data-order-form=classic]", ClassicOrder);
            Assert.Equal(HttpStatusCode.OK, reviewed.StatusCode);
            placed = await client.SubmitAsync(await reviewed.HtmlAsync(), "form[data-order-form=review]");
        }
        else
        {
            var quantity = later.Find("[data-grid-row][data-sku=VLV-400] [data-qty]").GetAttribute("name")!;
            placed = await client.SubmitAsync(later, "form[data-order-form=express]", (quantity, "2"));
        }

        using (placed)
        {
            Assert.Equal(HttpStatusCode.Redirect, placed.StatusCode);
        }

        var impression = Assert.Single(impressions.GetMeasurementSnapshot());
        var session = (string)impression.Tags["session_id"]!;
        Assert.Matches("^[0-9a-f]{32}$", session);
        Assert.NotEqual(protectedCookie, session);
        Assert.DoesNotContain("persona", impression.Tags.Keys);
        var conversion = Assert.Single(conversions.GetMeasurementSnapshot());
        Assert.Equal(session, conversion.Tags["session_id"]);
        Assert.Equal(impression.Tags["variant"], conversion.Tags["variant"]);
    }

    [Fact]
    public async Task A_forged_session_cookie_is_replaced_with_an_app_generated_pseudonym()
    {
        await using var factory = Active();
        using var impressions = factory.Collect<long>("orderops.experiment.impressions");
        using var client = factory.CreateAppClient();
        client.DefaultRequestHeaders.Add("Cookie", "nw_checkout_session=" + ClassicSession);

        using var response = await client.GetAsync("/orders/new");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(response.Headers.GetValues("Set-Cookie"), value => value.StartsWith("nw_checkout_session=", StringComparison.Ordinal));
        var session = (string)Assert.Single(impressions.GetMeasurementSnapshot()).Tags["session_id"]!;
        Assert.Matches("^[0-9a-f]{32}$", session);
        Assert.NotEqual(ClassicSession, session);
    }

    [Fact]
    public async Task Assigned_classic_stays_classic_through_review_and_place_even_when_the_flag_is_on()
    {
        await using var factory = Active(new TestFlags(ExpressPercentage: 100));
        using var client = Session(factory, ClassicSession);
        var form = await client.PageAsync("/orders/new");

        Assert.NotNull(form.QuerySelector("form[data-order-form=classic]"));
        using var rejected = await client.SubmitAsync(form, "form[data-order-form=classic]",
            [.. ClassicOrder, ("Lines[1].Sku", "SNS-110"), ("Lines[1].Quantity", "0")]);
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        Assert.NotNull((await rejected.HtmlAsync()).QuerySelector("form[data-order-form=classic]"));

        using var reviewed = await client.SubmitAsync(form, "form[data-order-form=classic]", ClassicOrder);
        Assert.Equal(HttpStatusCode.OK, reviewed.StatusCode);
        var review = await reviewed.HtmlAsync();
        Assert.NotNull(review.QuerySelector("form[data-order-form=review]"));
        var fields = review.FormFields("form[data-order-form=review]");
        fields.Add(new("Lines[1].Sku", "SNS-110"));
        fields.Add(new("Lines[1].Quantity", "0"));
        using var invalidPlace = await client.PostAsync("/orders/place", new FormUrlEncodedContent(fields));
        Assert.Equal(HttpStatusCode.BadRequest, invalidPlace.StatusCode);
        Assert.NotNull((await invalidPlace.HtmlAsync()).QuerySelector("form[data-order-form=classic]"));

        using var placed = await client.SubmitAsync(review, "form[data-order-form=review]");
        Assert.Equal(HttpStatusCode.Redirect, placed.StatusCode);
    }

    [Fact]
    public async Task Assigned_express_posts_the_grid_even_when_the_feature_flag_is_off()
    {
        await using var factory = Active();
        using var client = Session(factory, ExpressSession, "bob");
        var form = await client.PageAsync("/orders/new");
        Assert.NotNull(form.QuerySelector("form[data-order-form=express]"));

        using var wrongStep = await client.PostAsync("/orders/review", new FormUrlEncodedContent(form.FormFields("form[data-order-form=express]")));
        Assert.Equal(HttpStatusCode.BadRequest, wrongStep.StatusCode);
        Assert.NotNull((await wrongStep.HtmlAsync()).QuerySelector("form[data-order-form=express]"));

        using var rejected = await client.SubmitAsync(form, "form[data-order-form=express]");
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        Assert.NotNull((await rejected.HtmlAsync()).QuerySelector("form[data-order-form=express]"));
        var quantity = form.Find("[data-grid-row][data-sku=VLV-400] [data-qty]").GetAttribute("name")!;
        using var placed = await client.SubmitAsync(form, "form[data-order-form=express]", (quantity, "2"));
        Assert.Equal(HttpStatusCode.Redirect, placed.StatusCode);
    }

    [Theory]
    [InlineData(ClassicSession, "classic", true)]
    [InlineData(ExpressSession, "express", false)]
    public async Task Reorder_prefills_both_assigned_variants_without_exposing_the_details_page(
        string session, string formKind, bool expressFlag)
    {
        await using var factory = Active(expressFlag ? new TestFlags(ExpressPercentage: 100) : new TestFlags(Express: false));
        using var impressions = factory.Collect<long>("orderops.experiment.impressions");
        using var conversions = factory.Collect<long>("orderops.experiment.conversions");
        using var values = factory.Collect<double>("orderops.experiment.order.value");
        using var durations = factory.Collect<double>("orderops.experiment.checkout.duration");
        using var client = Session(factory, session);

        var details = await client.PageAsync("/orders/ORD-NW-2026-0103");
        var summaryBefore = await (await client.GetAsync("/api/experiments/summary")).JsonAsync();
        Assert.All(summaryBefore.GetProperty("variants").EnumerateArray(), item =>
            Assert.Equal(0, item.GetProperty("impressions").GetInt32()));
        Assert.Empty(impressions.GetMeasurementSnapshot());
        Assert.Empty(conversions.GetMeasurementSnapshot());
        Assert.Empty(values.GetMeasurementSnapshot());
        Assert.Empty(durations.GetMeasurementSnapshot());

        var form = await client.PageAsync(details.Find("[data-reorder]").GetAttribute("href")!);
        HttpResponseMessage placed;
        if (formKind == "classic")
        {
            var fields = form.FormFields("form[data-order-form=classic]").ToDictionary(field => field.Key, field => field.Value);
            Assert.Equal(("PMP-330", "1", "BRG-204", "20"),
                (fields["Lines[0].Sku"], fields["Lines[0].Quantity"], fields["Lines[1].Sku"], fields["Lines[1].Quantity"]));
            using var reviewed = await client.SubmitAsync(form, "form[data-order-form=classic]",
                ClassicOrder.Where(field => !field.Name.StartsWith("Lines[", StringComparison.Ordinal)).ToArray());
            Assert.Equal(HttpStatusCode.OK, reviewed.StatusCode);
            placed = await client.SubmitAsync(await reviewed.HtmlAsync(), "form[data-order-form=review]");
        }
        else
        {
            Assert.Equal("1", form.Find("[data-grid-row][data-sku=PMP-330] [data-qty]").GetAttribute("value"));
            Assert.Equal("20", form.Find("[data-grid-row][data-sku=BRG-204] [data-qty]").GetAttribute("value"));
            placed = await client.SubmitAsync(form, "form[data-order-form=express]");
        }

        using (placed)
        {
            Assert.Equal(HttpStatusCode.Redirect, placed.StatusCode);
            var order = await client.PageAsync(placed.Headers.Location!.OriginalString);
            Assert.Contains("PMP-330", order.TextOf("[data-order-lines]"));
            Assert.Contains("BRG-204", order.TextOf("[data-order-lines]"));
        }

        var summaryAfter = await (await client.GetAsync("/api/experiments/summary")).JsonAsync();
        var variant = formKind == "classic" ? "Classic" : "Express";
        Assert.Equal(1, Variant(summaryAfter, variant).GetProperty("impressions").GetInt32());
        Assert.Equal(1, Variant(summaryAfter, variant).GetProperty("conversions").GetInt32());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Disabled_checkout_retains_its_original_reorder_behavior(bool expressFlag)
    {
        await using var factory = new OrderOpsFactory(new FactoryOptions { Flags = new TestFlags(Express: expressFlag, ExpressPercentage: 100) });
        using var client = factory.CreateAppClient("bob");

        var details = await client.PageAsync("/orders/ORD-NW-2026-0103");
        var form = await client.PageAsync("/orders/new?from=ORD-NW-2026-0103");

        if (expressFlag)
        {
            Assert.Equal("/orders/new?from=ORD-NW-2026-0103", details.Find("[data-reorder]").GetAttribute("href"));
            Assert.Equal("1", form.Find("[data-grid-row][data-sku=PMP-330] [data-qty]").GetAttribute("value"));
        }
        else
        {
            Assert.Null(details.QuerySelector("[data-reorder]"));
            var fields = form.FormFields("form[data-order-form=classic]").ToDictionary(field => field.Key, field => field.Value);
            Assert.Equal(string.Empty, fields["Lines[0].Sku"]);
        }
    }

    [Fact]
    public async Task Summary_and_measurements_count_each_session_once_with_value_and_duration()
    {
        await using var factory = Active();
        using var impressions = factory.Collect<long>("orderops.experiment.impressions");
        using var conversions = factory.Collect<long>("orderops.experiment.conversions");
        using var values = factory.Collect<double>("orderops.experiment.order.value");
        using var durations = factory.Collect<double>("orderops.experiment.checkout.duration");
        using var classic = Session(factory, ClassicSession);
        using var express = Session(factory, ExpressSession, "bob");

        var classicForm = await classic.PageAsync("/orders/new");
        await classic.PageAsync("/orders/new");
        var expressForm = await express.PageAsync("/orders/new");
        ((FixedClock)factory.Service<TimeProvider>()).Advance(TimeSpan.FromSeconds(12));
        using var reviewed = await classic.SubmitAsync(classicForm, "form[data-order-form=classic]", ClassicOrder);
        using var classicOrder = await classic.SubmitAsync(await reviewed.HtmlAsync(), "form[data-order-form=review]");
        var quantity = expressForm.Find("[data-grid-row][data-sku=VLV-400] [data-qty]").GetAttribute("name")!;
        using var expressOrder = await express.SubmitAsync(expressForm, "form[data-order-form=express]", (quantity, "3"));
        Assert.Equal(HttpStatusCode.Redirect, classicOrder.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, expressOrder.StatusCode);

        using var summaryResponse = await classic.GetAsync("/api/experiments/summary");
        Assert.Equal(HttpStatusCode.OK, summaryResponse.StatusCode);
        var summary = await summaryResponse.JsonAsync();
        Assert.True(summary.GetProperty("enabled").GetBoolean());
        Assert.Equal(RunId, summary.GetProperty("runId").GetString());
        Assert.Equal(new DateTimeOffset(2026, 3, 5, 10, 0, 0, TimeSpan.Zero), summary.GetProperty("startedAtUtc").GetDateTimeOffset());
        var classicSummary = Variant(summary, "Classic");
        var expressSummary = Variant(summary, "Express");
        Assert.Equal((1, 1, 1.0, 21.65m), (classicSummary.GetProperty("impressions").GetInt32(), classicSummary.GetProperty("conversions").GetInt32(), classicSummary.GetProperty("conversionRate").GetDouble(), classicSummary.GetProperty("averageOrderValue").GetDecimal()));
        Assert.Equal((1, 1, 1.0, 32.48m), (expressSummary.GetProperty("impressions").GetInt32(), expressSummary.GetProperty("conversions").GetInt32(), expressSummary.GetProperty("conversionRate").GetDouble(), expressSummary.GetProperty("averageOrderValue").GetDecimal()));
        Assert.Equal(21.65m, classicSummary.GetProperty("totalOrderValue").GetDecimal());
        Assert.Equal(12_000.0, classicSummary.GetProperty("averageCheckoutDurationMs").GetDouble());

        Assert.Equal(2, impressions.GetMeasurementSnapshot().Count);
        Assert.Equal(2, conversions.GetMeasurementSnapshot().Count);
        Assert.Equal(new[] { 21.65, 32.48 }, values.GetMeasurementSnapshot().Select(item => item.Value));
        Assert.Equal(new[] { 12_000.0, 12_000.0 }, durations.GetMeasurementSnapshot().Select(item => item.Value));
        var build = factory.Service<BuildInfo>();
        foreach (var tags in impressions.GetMeasurementSnapshot().Select(item => item.Tags)
            .Concat(conversions.GetMeasurementSnapshot().Select(item => item.Tags))
            .Concat(values.GetMeasurementSnapshot().Select(item => item.Tags))
            .Concat(durations.GetMeasurementSnapshot().Select(item => item.Tags)))
        {
            Assert.Equal(RunId, tags["experiment_run_id"]);
            Assert.Contains((string)tags["variant"]!, new[] { "Classic", "Express" });
            Assert.Contains((string)tags["session_id"]!, new[] { ClassicSession, ExpressSession });
            Assert.Equal(("local", build.Version, build.GitShaShort), (tags["slot"], tags["version"], tags["gitSha"]));
        }

        var flags = await classic.PageAsync("/flags");
        Assert.Contains(RunId, flags.TextOf("[data-experiment-summary]"));
        Assert.Contains("Classic", flags.TextOf("[data-experiment-summary]"));
        Assert.Contains("Express", flags.TextOf("[data-experiment-summary]"));
        Assert.Contains("$21.65", flags.TextOf("[data-experiment-summary]"));
        Assert.Contains("12.0 s", flags.TextOf("[data-experiment-summary]"));
    }

    [Fact]
    public async Task Concurrent_page_loads_record_only_one_impression_for_the_session()
    {
        await using var factory = Active();
        using var impressions = factory.Collect<long>("orderops.experiment.impressions");
        using var client = Session(factory, ClassicSession);

        var responses = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => client.GetAsync("/orders/new")));
        foreach (var response in responses)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            response.Dispose();
        }

        var summary = await (await client.GetAsync("/api/experiments/summary")).JsonAsync();
        Assert.Equal(1, Variant(summary, "Classic").GetProperty("impressions").GetInt32());
        Assert.Single(impressions.GetMeasurementSnapshot());
    }

    [Fact]
    public async Task Repeated_orders_in_one_session_do_not_inflate_conversion_rate_or_value()
    {
        await using var factory = Active();
        using var conversions = factory.Collect<long>("orderops.experiment.conversions");
        using var values = factory.Collect<double>("orderops.experiment.order.value");
        using var client = Session(factory, ClassicSession);
        var form = await client.PageAsync("/orders/new");
        using var reviewed = await client.SubmitAsync(form, "form[data-order-form=classic]", ClassicOrder);
        var review = await reviewed.HtmlAsync();

        using var first = await client.SubmitAsync(review, "form[data-order-form=review]");
        using var second = await client.SubmitAsync(review, "form[data-order-form=review]");

        Assert.Equal(HttpStatusCode.Redirect, first.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, second.StatusCode);
        var summary = await (await client.GetAsync("/api/experiments/summary")).JsonAsync();
        var classic = Variant(summary, "Classic");
        Assert.Equal((1, 1, 1.0, 21.65m), (classic.GetProperty("impressions").GetInt32(), classic.GetProperty("conversions").GetInt32(), classic.GetProperty("conversionRate").GetDouble(), classic.GetProperty("totalOrderValue").GetDecimal()));
        Assert.Single(conversions.GetMeasurementSnapshot());
        Assert.Single(values.GetMeasurementSnapshot());
    }

    [Fact]
    public async Task Concurrent_conversions_for_one_session_are_recorded_once()
    {
        await using var factory = Active();
        using var impressions = factory.Collect<long>("orderops.experiment.impressions");
        using var conversions = factory.Collect<long>("orderops.experiment.conversions");
        using var values = factory.Collect<double>("orderops.experiment.order.value");
        using var durations = factory.Collect<double>("orderops.experiment.checkout.duration");
        var summary = factory.Service<CheckoutExperimentSummary>();
        summary.Impression(RunId, ClassicSession, "Classic");

        using var start = new Barrier(16);
        await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => Task.Factory.StartNew(() =>
        {
            Assert.True(start.SignalAndWait(TimeSpan.FromSeconds(10)));
            summary.Conversion(RunId, ClassicSession, "Classic", 21.65m);
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)));

        var variant = summary.Snapshot(true, RunId).Variants.Single(item => item.Variant == "Classic");
        Assert.Equal((1, 1, 21.65m), (variant.Impressions, variant.Conversions, variant.TotalOrderValue));
        Assert.Single(impressions.GetMeasurementSnapshot());
        Assert.Single(conversions.GetMeasurementSnapshot());
        Assert.Single(values.GetMeasurementSnapshot());
        Assert.Single(durations.GetMeasurementSnapshot());
    }

    [Fact]
    public async Task Summary_calculates_conversion_rate_and_average_from_distinct_shoppers()
    {
        await using var factory = Active();
        using var first = Session(factory, ClassicSession);
        using var second = Session(factory, "00000000000000000000000000000002");
        using var third = Session(factory, "00000000000000000000000000000003");
        var firstForm = await first.PageAsync("/orders/new");
        var secondForm = await second.PageAsync("/orders/new");
        await third.PageAsync("/orders/new");

        using var firstReview = await first.SubmitAsync(firstForm, "form[data-order-form=classic]", ClassicOrder);
        using var firstOrder = await first.SubmitAsync(await firstReview.HtmlAsync(), "form[data-order-form=review]");
        using var secondReview = await second.SubmitAsync(secondForm, "form[data-order-form=classic]",
            [.. ClassicOrder.Where(field => field.Name != "Lines[0].Quantity"), ("Lines[0].Quantity", "4")]);
        using var secondOrder = await second.SubmitAsync(await secondReview.HtmlAsync(), "form[data-order-form=review]");
        Assert.Equal(HttpStatusCode.Redirect, firstOrder.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, secondOrder.StatusCode);

        var summary = await (await first.GetAsync("/api/experiments/summary")).JsonAsync();
        var classic = Variant(summary, "Classic");
        Assert.Equal(3, classic.GetProperty("impressions").GetInt32());
        Assert.Equal(2, classic.GetProperty("conversions").GetInt32());
        Assert.Equal(2.0 / 3, classic.GetProperty("conversionRate").GetDouble(), 10);
        Assert.Equal(64.95m, classic.GetProperty("totalOrderValue").GetDecimal());
        Assert.Equal(32.48m, classic.GetProperty("averageOrderValue").GetDecimal());
    }

    [Fact]
    public async Task A_direct_order_without_an_impression_is_not_attributed_to_the_experiment()
    {
        await using var factory = Active();
        using var conversions = factory.Collect<long>("orderops.experiment.conversions");
        using var client = Session(factory, ClassicSession);
        var attachments = await client.PageAsync("/attachments");
        var token = attachments.Find("input[name=__RequestVerificationToken]").GetAttribute("value")!;
        var fields = ClassicOrder.Select(field => new KeyValuePair<string, string>(field.Name, field.Value!)).ToList();
        fields.Add(new("__RequestVerificationToken", token));

        using var response = await client.PostAsync("/orders/place", new FormUrlEncodedContent(fields));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var summary = await (await client.GetAsync("/api/experiments/summary")).JsonAsync();
        Assert.Equal(0, Variant(summary, "Classic").GetProperty("conversions").GetInt32());
        Assert.Empty(conversions.GetMeasurementSnapshot());
    }

    [Fact]
    public async Task Switching_run_id_starts_a_separate_summary_and_new_stable_assignment()
    {
        await using var factory = Active();
        using var client = Session(factory, ClassicSession);
        var first = await client.PageAsync("/orders/new");
        Assert.NotNull(first.QuerySelector("form[data-order-form=classic]"));
        var before = await (await client.GetAsync("/api/experiments/summary")).JsonAsync();
        Assert.Equal(1, Variant(before, "Classic").GetProperty("impressions").GetInt32());

        ((FixedClock)factory.Service<TimeProvider>()).Advance(TimeSpan.FromSeconds(5));
        var configuration = (IConfigurationRoot)factory.Service<IConfiguration>();
        configuration["CheckoutExperiment:RunId"] = "cohort-2";
        configuration.Reload();
        var next = await client.PageAsync("/orders/new");
        var summary = await (await client.GetAsync("/api/experiments/summary")).JsonAsync();

        Assert.NotNull(next.QuerySelector("form[data-order-form=express]"));
        Assert.Equal("cohort-2", summary.GetProperty("runId").GetString());
        Assert.Equal(new DateTimeOffset(2026, 3, 5, 10, 0, 5, TimeSpan.Zero), summary.GetProperty("startedAtUtc").GetDateTimeOffset());
        Assert.Equal(0, Variant(summary, "Classic").GetProperty("impressions").GetInt32());
        Assert.Equal(1, Variant(summary, "Express").GetProperty("impressions").GetInt32());
    }

    [Fact]
    public async Task Distinct_sessions_are_distributed_between_both_experiment_variants()
    {
        await using var factory = Active();
        for (var number = 1; number <= 64; number++)
        {
            using var client = Session(factory, number.ToString("x32", System.Globalization.CultureInfo.InvariantCulture));
            using var response = await client.GetAsync("/orders/new");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        using var observer = factory.CreateAppClient();
        var summary = await (await observer.GetAsync("/api/experiments/summary")).JsonAsync();
        var classic = Variant(summary, "Classic").GetProperty("impressions").GetInt32();
        var express = Variant(summary, "Express").GetProperty("impressions").GetInt32();
        Assert.Equal(64, classic + express);
        Assert.InRange(classic, 20, 44);
        Assert.InRange(express, 20, 44);
    }

    [Fact]
    public async Task Preview_does_not_convert_a_session_with_an_existing_real_impression()
    {
        await using var factory = Active();
        using var conversions = factory.Collect<long>("orderops.experiment.conversions");
        using var client = Session(factory, ClassicSession);
        await client.PageAsync("/orders/new");

        var preview = await client.PageAsync("/orders/new?variant=A");
        using var reviewed = await client.SubmitAsync(preview, "form[data-order-form=classic]", ClassicOrder);
        using var placed = await client.SubmitAsync(await reviewed.HtmlAsync(), "form[data-order-form=review]");

        Assert.Equal(HttpStatusCode.Redirect, placed.StatusCode);
        var summary = await (await client.GetAsync("/api/experiments/summary")).JsonAsync();
        Assert.Equal(1, Variant(summary, "Classic").GetProperty("impressions").GetInt32());
        Assert.Equal(0, Variant(summary, "Classic").GetProperty("conversions").GetInt32());
        Assert.Empty(conversions.GetMeasurementSnapshot());
    }

    [Theory]
    [InlineData("a", "A", "classic", ClassicSession)]
    [InlineData("b", "B", "express", ExpressSession)]
    public async Task Preview_navigation_keeps_the_variant_and_does_not_change_experiment_measurements(
        string requested, string variant, string formKind, string session)
    {
        await using var factory = Active(formKind == "classic" ? new TestFlags(ExpressPercentage: 100) : new TestFlags(Express: false));
        using var impressions = factory.Collect<long>("orderops.experiment.impressions");
        using var conversions = factory.Collect<long>("orderops.experiment.conversions");
        using var values = factory.Collect<double>("orderops.experiment.order.value");
        using var durations = factory.Collect<double>("orderops.experiment.checkout.duration");
        using var client = Session(factory, session);

        await client.PageAsync("/orders/new");
        var before = (await (await client.GetAsync("/api/experiments/summary")).JsonAsync()).GetRawText();
        Assert.Single(impressions.GetMeasurementSnapshot());

        var form = await client.PageAsync("/orders/new?variant=" + requested);
        form = await client.PageAsync(PreviewLink(form, "[data-persona-link=bob]", variant));
        Assert.Equal("bob", form.Body!.GetAttribute("data-persona"));
        var selector = $"form[data-order-form={formKind}]";
        using var invalid = await client.SubmitAsync(form, selector);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        form = await client.PageAsync(PreviewLink(await invalid.HtmlAsync(), "[data-persona-link=alice]", variant));
        form = await client.PageAsync(PreviewLink(form, ".header-actions a", variant));

        HttpResponseMessage placed;
        if (formKind == "classic")
        {
            using var reviewed = await client.SubmitAsync(form, selector, ClassicOrder);
            Assert.Equal(HttpStatusCode.OK, reviewed.StatusCode);
            var review = await reviewed.HtmlAsync();
            form = await client.PageAsync(PreviewLink(review, "[data-persona-link=bob]", variant));
            using var reviewedAgain = await client.SubmitAsync(form, selector, ClassicOrder);
            Assert.Equal(HttpStatusCode.OK, reviewedAgain.StatusCode);
            review = await reviewedAgain.HtmlAsync();
            form = await client.PageAsync(PreviewLink(review, "form[data-order-form=review] a.btn--ghost", variant));
            using var finalReview = await client.SubmitAsync(form, selector, ClassicOrder);
            Assert.Equal(HttpStatusCode.OK, finalReview.StatusCode);
            placed = await client.SubmitAsync(await finalReview.HtmlAsync(), "form[data-order-form=review]");
        }
        else
        {
            var quantity = form.Find("[data-grid-row][data-sku=VLV-400] [data-qty]").GetAttribute("name")!;
            placed = await client.SubmitAsync(form, selector, (quantity, "2"));
        }

        using (placed)
        {
            Assert.Equal(HttpStatusCode.Redirect, placed.StatusCode);
            var details = await client.PageAsync(placed.Headers.Location!.OriginalString);
            var next = await client.PageAsync(PreviewLink(details, ".header-actions a", variant));
            Assert.NotNull(next.QuerySelector("[data-experiment-preview]"));
            var reordered = await client.PageAsync(PreviewLink(details, "[data-reorder]", variant));
            Assert.NotNull(reordered.QuerySelector("[data-experiment-preview]"));
        }

        var after = (await (await client.GetAsync("/api/experiments/summary")).JsonAsync()).GetRawText();
        Assert.Equal(before, after);
        Assert.Single(impressions.GetMeasurementSnapshot());
        Assert.Empty(conversions.GetMeasurementSnapshot());
        Assert.Empty(values.GetMeasurementSnapshot());
        Assert.Empty(durations.GetMeasurementSnapshot());
    }

    [Fact]
    public async Task Invalid_preview_variant_is_ignored_and_real_experiment_traffic_is_measured()
    {
        await using var factory = Active();
        using var impressions = factory.Collect<long>("orderops.experiment.impressions");
        using var conversions = factory.Collect<long>("orderops.experiment.conversions");
        using var values = factory.Collect<double>("orderops.experiment.order.value");
        using var durations = factory.Collect<double>("orderops.experiment.checkout.duration");
        using var client = Session(factory, ClassicSession);

        var form = await client.PageAsync("/orders/new?variant=invalid");
        Assert.Null(form.QuerySelector("[data-experiment-preview]"));
        Assert.DoesNotContain("variant=", form.Find("[data-persona-link=bob]").GetAttribute("href")!);
        Assert.DoesNotContain("variant=", form.Find(".header-actions a").GetAttribute("href")!);
        using var reviewed = await client.SubmitAsync(form, "form[data-order-form=classic]", ClassicOrder);
        var review = await reviewed.HtmlAsync();
        Assert.DoesNotContain("variant=", review.Find("form[data-order-form=review] a.btn--ghost").GetAttribute("href")!);
        using var placed = await client.SubmitAsync(review, "form[data-order-form=review]");

        Assert.Equal(HttpStatusCode.Redirect, placed.StatusCode);
        var summary = await (await client.GetAsync("/api/experiments/summary")).JsonAsync();
        Assert.Equal(1, Variant(summary, "Classic").GetProperty("impressions").GetInt32());
        Assert.Equal(1, Variant(summary, "Classic").GetProperty("conversions").GetInt32());
        Assert.Single(impressions.GetMeasurementSnapshot());
        Assert.Single(conversions.GetMeasurementSnapshot());
        Assert.Single(values.GetMeasurementSnapshot());
        Assert.Single(durations.GetMeasurementSnapshot());
    }

    [Theory]
    [InlineData("A", "classic")]
    [InlineData("B", "express")]
    public async Task Trainer_preview_is_propagated_through_the_flow_but_never_measured(string variant, string formKind)
    {
        await using var factory = Active();
        using var impressions = factory.Collect<long>("orderops.experiment.impressions");
        using var conversions = factory.Collect<long>("orderops.experiment.conversions");
        using var values = factory.Collect<double>("orderops.experiment.order.value");
        using var durations = factory.Collect<double>("orderops.experiment.checkout.duration");
        using var orders = factory.Collect<long>("orderops.orders.created");
        using var client = Session(factory, formKind == "classic" ? ExpressSession : ClassicSession, "bob");

        var form = await client.PageAsync("/orders/new?variant=" + variant);
        var selector = $"form[data-order-form={formKind}]";
        Assert.Contains("variant=" + variant, form.Find(selector).GetAttribute("action"));
        using var invalid = await client.SubmitAsync(form, selector);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Contains("variant=" + variant, (await invalid.HtmlAsync()).Find(selector).GetAttribute("action"));

        HttpResponseMessage placed;
        if (formKind == "classic")
        {
            using var reviewed = await client.SubmitAsync(form, selector, ClassicOrder);
            Assert.Equal(HttpStatusCode.OK, reviewed.StatusCode);
            var review = await reviewed.HtmlAsync();
            Assert.Contains("variant=" + variant, review.Find("form[data-order-form=review]").GetAttribute("action"));
            placed = await client.SubmitAsync(review, "form[data-order-form=review]");
        }
        else
        {
            var quantity = form.Find("[data-grid-row][data-sku=VLV-400] [data-qty]").GetAttribute("name")!;
            placed = await client.SubmitAsync(form, selector, (quantity, "2"));
        }

        using (placed)
        {
            Assert.Equal(HttpStatusCode.Redirect, placed.StatusCode);
        }

        var summary = await (await client.GetAsync("/api/experiments/summary")).JsonAsync();
        Assert.All(summary.GetProperty("variants").EnumerateArray(), item =>
        {
            Assert.Equal(0, item.GetProperty("impressions").GetInt32());
            Assert.Equal(0, item.GetProperty("conversions").GetInt32());
        });
        Assert.Empty(impressions.GetMeasurementSnapshot());
        Assert.Empty(conversions.GetMeasurementSnapshot());
        Assert.Empty(values.GetMeasurementSnapshot());
        Assert.Empty(durations.GetMeasurementSnapshot());
        Assert.Single(orders.GetMeasurementSnapshot());
    }
}
