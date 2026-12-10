using System.Diagnostics;
using System.Diagnostics.Metrics;
using Northwind.OrderOps.Web.Configuration;

namespace Northwind.OrderOps.Web.Telemetry;

/// <summary>Names shared by the tracing and metrics registration.</summary>
public static class OrderOpsTelemetry
{
    /// <summary>Name of the <see cref="ActivitySource"/> and of the <see cref="Meter"/>.</summary>
    public const string Name = "Northwind.OrderOps";

    public static ActivitySource Source { get; } = new(Name);
}

/// <summary>
/// The custom metrics of the lab: orders, traffic, feature flag evaluations, the dark-launched recommendations and
/// simulated faults. Every measurement carries <c>slot</c>, <c>version</c> and <c>gitSha</c> so a canary can be compared
/// with production.
/// </summary>
public sealed class OrderOpsMetrics
{
    private readonly KeyValuePair<string, object?>[] _common;
    private readonly Counter<long> _ordersCreated;
    private readonly Histogram<double> _orderValue;
    private readonly Histogram<double> _orderDiscount;
    private readonly Counter<long> _requests;
    private readonly Counter<long> _featureEvaluations;
    private readonly Counter<long> _shadowRuns;
    private readonly Counter<long> _shadowCandidates;
    private readonly Histogram<double> _shadowDuration;
    private readonly Counter<long> _faults;
    private readonly Counter<long> _uploads;
    private readonly Counter<long> _experimentImpressions;
    private readonly Counter<long> _experimentConversions;
    private readonly Histogram<double> _experimentOrderValue;
    private readonly Histogram<double> _experimentCheckoutDuration;

    public OrderOpsMetrics(IMeterFactory meterFactory, BuildInfo build)
    {
        ArgumentNullException.ThrowIfNull(meterFactory);
        ArgumentNullException.ThrowIfNull(build);

        _common =
        [
            new("slot", build.Slot),
            new("version", build.Version),
            new("gitSha", build.GitShaShort),
        ];

        var meter = meterFactory.Create(new MeterOptions(OrderOpsTelemetry.Name) { Version = build.Version });

        _ordersCreated = meter.CreateCounter<long>("orderops.orders.created", "{order}", "Orders placed through the web app or the API.");
        _orderValue = meter.CreateHistogram<double>("orderops.orders.value", "USD", "Total of each order, tax included.");
        _orderDiscount = meter.CreateHistogram<double>("orderops.orders.discount", "USD", "Bulk discount given on each order (0 when the flag is off).");
        _requests = meter.CreateCounter<long>("orderops.traffic.requests", "{request}", "Requests to pages and API routes, health probes and static files excluded.");
        _featureEvaluations = meter.CreateCounter<long>("orderops.feature.evaluations", "{evaluation}", "Feature flag evaluations where the flag decided a code path.");
        _shadowRuns = meter.CreateCounter<long>("orderops.recommendations.shadow", "{run}", "Dark-launched recommendation runs. The result is never rendered.");
        _shadowCandidates = meter.CreateCounter<long>("orderops.recommendations.shadow.candidates", "{item}", "Candidate items produced by the dark-launched recommendation runs.");
        _shadowDuration = meter.CreateHistogram<double>("orderops.recommendations.shadow.duration", "ms", "Time spent in one dark-launched recommendation run.");
        _faults = meter.CreateCounter<long>("orderops.faults.simulated", "{fault}", "Faults produced by POST /api/diagnostics/simulate.");
        _uploads = meter.CreateCounter<long>("orderops.attachments.uploaded", "{attachment}", "Attachments uploaded.");
        _experimentImpressions = meter.CreateCounter<long>("orderops.experiment.impressions", "{session}", "Distinct checkout experiment sessions.");
        _experimentConversions = meter.CreateCounter<long>("orderops.experiment.conversions", "{session}", "Experiment sessions with a successful checkout.");
        _experimentOrderValue = meter.CreateHistogram<double>("orderops.experiment.order.value", "USD", "The first order value of each converted experiment session.");
        _experimentCheckoutDuration = meter.CreateHistogram<double>("orderops.experiment.checkout.duration", "ms", "Time from first impression to conversion.");
    }

    public void OrderCreated(string persona, bool bulkDiscountApplied, decimal total, decimal discount)
    {
        var tags = Tags();
        tags.Add("persona", persona);
        tags.Add("bulk_discount", bulkDiscountApplied);

        _ordersCreated.Add(1, tags);
        _orderValue.Record((double)total, tags);
        _orderDiscount.Record((double)discount, tags);
    }

    public void Request(string route, string method, int statusCode, string persona)
    {
        var tags = Tags();
        tags.Add("route", route);
        tags.Add("method", method);
        tags.Add("status_class", $"{statusCode / 100}xx");
        tags.Add("persona", persona);
        _requests.Add(1, tags);
    }

    public void FeatureEvaluated(string feature, bool enabled, string persona)
    {
        var tags = Tags();
        tags.Add("feature", feature);
        tags.Add("enabled", enabled);
        tags.Add("persona", persona);
        _featureEvaluations.Add(1, tags);
    }

    public void ShadowRecommendation(string surface, string persona, int candidates, double elapsedMs)
    {
        var tags = Tags();
        tags.Add("surface", surface);
        tags.Add("persona", persona);

        _shadowRuns.Add(1, tags);
        _shadowCandidates.Add(candidates, tags);
        _shadowDuration.Record(elapsedMs, tags);
    }

    public void FaultSimulated(string kind, int statusCode)
    {
        var tags = Tags();
        tags.Add("kind", kind);
        tags.Add("status_code", statusCode);
        _faults.Add(1, tags);
    }

    public void AttachmentUploaded(string contentType)
    {
        var tags = Tags();
        tags.Add("content_type", contentType);
        _uploads.Add(1, tags);
    }

    public void ExperimentImpression(string runId, string variant, string sessionId) =>
        _experimentImpressions.Add(1, ExperimentTags(runId, variant, sessionId));

    public void ExperimentConversion(string runId, string variant, string sessionId, decimal orderValue, double? durationMs)
    {
        var tags = ExperimentTags(runId, variant, sessionId);
        _experimentConversions.Add(1, tags);
        _experimentOrderValue.Record((double)orderValue, tags);
        if (durationMs is { } elapsed)
        {
            _experimentCheckoutDuration.Record(elapsed, tags);
        }
    }

    private TagList ExperimentTags(string runId, string variant, string sessionId)
    {
        var tags = Tags();
        tags.Add("experiment_run_id", runId);
        tags.Add("variant", variant);
        tags.Add("session_id", sessionId);
        return tags;
    }

    private TagList Tags() => new(_common);
}
