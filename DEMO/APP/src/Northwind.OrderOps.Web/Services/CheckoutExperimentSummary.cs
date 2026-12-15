using Northwind.OrderOps.Web.Telemetry;

namespace Northwind.OrderOps.Web.Services;

public sealed record CheckoutVariantSummary(
    string Variant,
    int Impressions,
    int Conversions,
    double ConversionRate,
    decimal TotalOrderValue,
    decimal AverageOrderValue,
    double? AverageCheckoutDurationMs);

public sealed record CheckoutExperimentReport(
    bool Enabled,
    string RunId,
    DateTimeOffset StartedAtUtc,
    IReadOnlyList<CheckoutVariantSummary> Variants);

/// <summary>Per-instance, per-run counts of distinct sessions and their first successful checkout.</summary>
public sealed class CheckoutExperimentSummary(TimeProvider clock, OrderOpsMetrics metrics)
{
    private readonly object _gate = new();
    private readonly Dictionary<string, RunState> _runs = new(StringComparer.Ordinal);

    public void Impression(string runId, string sessionId, string variant)
    {
        var added = false;
        lock (_gate)
        {
            added = Run(runId).Sessions.TryAdd(sessionId, new SessionState(variant, clock.GetUtcNow()));
        }

        if (added)
        {
            metrics.ExperimentImpression(runId, variant, sessionId);
        }
    }

    public void Conversion(string runId, string sessionId, string variant, decimal orderValue)
    {
        double? duration = null;
        var converted = false;
        lock (_gate)
        {
            if (_runs.TryGetValue(runId, out var run)
                && run.Sessions.TryGetValue(sessionId, out var session)
                && session.Variant == variant
                && !session.Converted)
            {
                var elapsed = clock.GetUtcNow() - session.StartedAtUtc;
                duration = elapsed >= TimeSpan.Zero ? elapsed.TotalMilliseconds : null;
                session.Converted = true;
                session.OrderValue = orderValue;
                session.DurationMs = duration;
                converted = true;
            }
        }

        if (converted)
        {
            metrics.ExperimentConversion(runId, variant, sessionId, orderValue, duration);
        }
    }

    public CheckoutExperimentReport Snapshot(bool enabled, string runId)
    {
        lock (_gate)
        {
            var run = Run(runId);
            return new CheckoutExperimentReport(enabled, runId, run.StartedAtUtc,
            [
                Summarize(run, "Classic"),
                Summarize(run, "Express"),
            ]);
        }
    }

    private RunState Run(string runId)
    {
        if (!_runs.TryGetValue(runId, out var run))
        {
            run = new RunState(clock.GetUtcNow());
            _runs.Add(runId, run);
        }

        return run;
    }

    private static CheckoutVariantSummary Summarize(RunState run, string variant)
    {
        var sessions = run.Sessions.Values.Where(session => session.Variant == variant).ToArray();
        var conversions = sessions.Where(session => session.Converted).ToArray();
        var value = conversions.Sum(session => session.OrderValue);
        var durations = conversions.Select(session => session.DurationMs).OfType<double>().ToArray();
        return new CheckoutVariantSummary(
            variant,
            sessions.Length,
            conversions.Length,
            sessions.Length == 0 ? 0 : (double)conversions.Length / sessions.Length,
            value,
            conversions.Length == 0 ? 0 : decimal.Round(value / conversions.Length, 2),
            durations.Length == 0 ? null : durations.Average());
    }

    private sealed class RunState(DateTimeOffset startedAtUtc)
    {
        public DateTimeOffset StartedAtUtc { get; } = startedAtUtc;

        public Dictionary<string, SessionState> Sessions { get; } = new(StringComparer.Ordinal);
    }

    private sealed class SessionState(string variant, DateTimeOffset startedAtUtc)
    {
        public string Variant { get; } = variant;

        public DateTimeOffset StartedAtUtc { get; } = startedAtUtc;

        public bool Converted { get; set; }

        public decimal OrderValue { get; set; }

        public double? DurationMs { get; set; }
    }
}
