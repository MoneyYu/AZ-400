using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Contoso.eShop.Hosting;

public sealed class EshopMetrics
{
    public const string InstrumentationName = "Contoso.eShop";
    public static readonly ActivitySource ActivitySource = new(InstrumentationName);

    private readonly BuildInfo _build;
    private readonly Counter<long> _impressions;
    private readonly Counter<long> _conversions;
    private readonly Histogram<double> _orderValue;
    private readonly Histogram<double> _checkoutDuration;
    private readonly Counter<long> _shadowRuns;
    private readonly Counter<long> _requests;

    public EshopMetrics(IMeterFactory meterFactory, BuildInfo build)
    {
        _build = build;
        var meter = meterFactory.Create(new MeterOptions(InstrumentationName) { Version = build.Version });
        _impressions = meter.CreateCounter<long>("eshop.experiment.impression", "{session}");
        _conversions = meter.CreateCounter<long>("eshop.experiment.conversion", "{session}");
        _orderValue = meter.CreateHistogram<double>("eshop.order.value", "USD");
        _checkoutDuration = meter.CreateHistogram<double>("eshop.experiment.checkout_duration_ms", "ms");
        _shadowRuns = meter.CreateCounter<long>("eshop.similar_items.shadow", "{run}");
        _requests = meter.CreateCounter<long>("eshop.request", "{request}");
    }

    public void Impression(string runId, string variant, string sessionId) =>
        _impressions.Add(1, ExperimentTags(runId, variant, sessionId));

    public void Conversion(string runId, string variant, string sessionId, decimal orderValue, double? durationMs)
    {
        var tags = ExperimentTags(runId, variant, sessionId);
        _conversions.Add(1, tags);
        _orderValue.Record((double)orderValue, tags);
        if (durationMs is { } elapsed)
        {
            _checkoutDuration.Record(elapsed, tags);
        }
    }

    public void Shadow(string persona, int candidates)
    {
        var tags = CommonTags();
        tags.Add("persona", persona);
        tags.Add("candidates", candidates);
        _shadowRuns.Add(1, tags);
    }

    public void Request(HttpContext context)
    {
        var tags = CommonTags();
        tags.Add("method", context.Request.Method);
        tags.Add("route", context.GetEndpoint()?.DisplayName ?? "unmatched");
        tags.Add("status_class", $"{context.Response.StatusCode / 100}xx");
        tags.Add("persona", Personas.Current(context));
        _requests.Add(1, tags);
    }

    private TagList ExperimentTags(string runId, string variant, string sessionId)
    {
        var tags = CommonTags();
        tags.Add("experiment_run_id", runId);
        tags.Add("variant", variant);
        tags.Add("session_id", sessionId);
        return tags;
    }

    private TagList CommonTags() =>
        new()
        {
            { "slot", _build.SlotRole },
            { "version", _build.Version },
            { "gitSha", _build.GitSha },
        };
}
