using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Net;
using Contoso.eShop.Core;
using Microsoft.AspNetCore.Mvc.Testing;
using WebProgram = Contoso.eShop.Web.Program;

namespace Contoso.eShop.IntegrationTests;

public sealed class TelemetryTests
{
    private sealed record Measurement(string Name, IReadOnlyDictionary<string, object?> Tags);

    [Fact]
    public async Task LiveExperimentEmitsTaggedMetricsAndPreviewDoesNot()
    {
        var measurements = new ConcurrentQueue<Measurement>();
        using var listener = CreateMeterListener(measurements);
        var runId = $"test-{Guid.NewGuid():N}";
        using var scope = new EshopTestScope()
            .Configure("CheckoutExperiment:Enabled", "true")
            .Configure("CheckoutExperiment:RunId", runId)
            .Configure("App:SlotRole", "staging");
        await using var app = scope.CreateApp<WebProgram>();
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        await CheckoutTests.AddItemAsync(client);
        var preview = await HtmlForms.GetAsync(client, "/Checkout?variant=A");
        using var previewOrder = await CheckoutTests.CompleteCheckoutAsync(client, preview);
        Assert.Equal(HttpStatusCode.Redirect, previewOrder.StatusCode);
        await CheckoutTests.AddItemAsync(client);
        var live = await HtmlForms.GetAsync(client, "/Checkout");
        using var order = await CheckoutTests.CompleteCheckoutAsync(client, live);
        Assert.Equal(HttpStatusCode.Redirect, order.StatusCode);

        var impression = measurements.Single(sample => sample.Name == "eshop.experiment.impression" &&
            Equals(sample.Tags.GetValueOrDefault("experiment_run_id"), runId));
        var sessionId = Assert.IsType<string>(impression.Tags["session_id"]);
        var variant = CheckoutTests.Variant(live);
        Assert.Equal(32, sessionId.Length);
        Assert.Equal(ExperimentAllocator.Allocate(runId, sessionId), variant);
        Assert.DoesNotContain(sessionId, live.DocumentElement!.OuterHtml, StringComparison.OrdinalIgnoreCase);

        foreach (var name in new[] { "eshop.experiment.impression", "eshop.experiment.conversion", "eshop.order.value", "eshop.experiment.checkout_duration_ms" })
        {
            var sample = Assert.Single(measurements, item => item.Name == name && Equals(item.Tags.GetValueOrDefault("session_id"), sessionId));
            Assert.Equal(runId, sample.Tags["experiment_run_id"]);
            Assert.Equal(variant, sample.Tags["variant"]);
            Assert.Equal("staging", sample.Tags["slot"]);
            Assert.False(string.IsNullOrWhiteSpace(sample.Tags["version"]?.ToString()));
            Assert.False(string.IsNullOrWhiteSpace(sample.Tags["gitSha"]?.ToString()));
        }

        Assert.Contains(measurements, item => item.Name == "eshop.request" &&
            Equals(item.Tags.GetValueOrDefault("slot"), "staging") &&
            Equals(item.Tags.GetValueOrDefault("persona"), "alice"));
    }

    [Fact]
    public async Task DarkLaunchEmitsShadowTelemetryWithoutRenderingRecommendations()
    {
        var measurements = new ConcurrentQueue<Measurement>();
        using var listener = CreateMeterListener(measurements);
        var activities = new ConcurrentQueue<string>();
        using var activityListener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Contoso.eShop",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStarted = activity => activities.Enqueue(activity.OperationName),
        };
        ActivitySource.AddActivityListener(activityListener);

        using var scope = new EshopTestScope().Configure("FeatureFlags:DarkLaunchSimilarItems", "true");
        await using var app = scope.CreateApp<WebProgram>();
        using var client = app.CreateClient();
        var page = await HtmlForms.GetAsync(client, "/Catalog/Details/ESH-001");

        Assert.DoesNotContain("Similar items", page.Body!.TextContent, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(measurements, item => item.Name == "eshop.similar_items.shadow");
        Assert.Contains("eshop.similar_items.shadow", activities);
    }

    private static MeterListener CreateMeterListener(ConcurrentQueue<Measurement> samples)
    {
        var listener = new MeterListener
        {
            InstrumentPublished = (instrument, current) =>
            {
                if (instrument.Meter.Name == "Contoso.eShop")
                {
                    current.EnableMeasurementEvents(instrument);
                }
            },
        };
        listener.SetMeasurementEventCallback<long>((instrument, _, tags, _) => Capture(samples, instrument.Name, tags));
        listener.SetMeasurementEventCallback<double>((instrument, _, tags, _) => Capture(samples, instrument.Name, tags));
        listener.Start();
        return listener;
    }

    private static void Capture(ConcurrentQueue<Measurement> samples, string name, ReadOnlySpan<KeyValuePair<string, object?>> tags)
    {
        var copy = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var tag in tags)
        {
            copy[tag.Key] = tag.Value;
        }

        samples.Enqueue(new Measurement(name, copy));
    }
}
