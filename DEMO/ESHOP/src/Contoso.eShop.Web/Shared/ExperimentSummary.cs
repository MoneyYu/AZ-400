namespace Contoso.eShop.Hosting;

public sealed record ExperimentVariantSummary(
    string Variant,
    int Impressions,
    int Conversions,
    double ConversionRate,
    decimal TotalOrderValue,
    decimal AverageOrderValue,
    double? AverageCheckoutDurationMs,
    double? P95CheckoutDurationMs);

public sealed record ExperimentReport(
    bool Enabled,
    string RunId,
    DateTimeOffset StartedAtUtc,
    IReadOnlyList<ExperimentVariantSummary> Variants);

public sealed class ExperimentSummary(TimeProvider clock, EshopMetrics metrics)
{
    private readonly object _gate = new();
    private readonly Dictionary<string, RunState> _runs = new(StringComparer.Ordinal);

    public void Impression(string runId, string sessionId, string variant)
    {
        bool added;
        lock (_gate)
        {
            added = Run(runId).Sessions.TryAdd(sessionId, new SessionState(variant, clock.GetUtcNow()));
        }

        if (added)
        {
            metrics.Impression(runId, variant, sessionId);
        }
    }

    public void Conversion(string runId, string sessionId, string variant, decimal orderValue)
    {
        double? duration = null;
        var converted = false;
        lock (_gate)
        {
            if (_runs.TryGetValue(runId, out var run) &&
                run.Sessions.TryGetValue(sessionId, out var session) &&
                session.Variant == variant && !session.Converted)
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
            metrics.Conversion(runId, variant, sessionId, orderValue, duration);
        }
    }

    public ExperimentReport Snapshot(bool enabled, string runId)
    {
        lock (_gate)
        {
            var run = Run(runId);
            return new ExperimentReport(enabled, runId, run.StartedAtUtc,
                [Summarize(run, "VariantA"), Summarize(run, "VariantB")]);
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

    private static ExperimentVariantSummary Summarize(RunState run, string variant)
    {
        var sessions = run.Sessions.Values.Where(session => session.Variant == variant).ToArray();
        var conversions = sessions.Where(session => session.Converted).ToArray();
        var value = conversions.Sum(session => session.OrderValue);
        var durations = conversions.Select(session => session.DurationMs).OfType<double>().Order().ToArray();
        return new ExperimentVariantSummary(
            variant,
            sessions.Length,
            conversions.Length,
            sessions.Length == 0 ? 0 : (double)conversions.Length / sessions.Length,
            value,
            conversions.Length == 0 ? 0 : decimal.Round(value / conversions.Length, 2),
            durations.Length == 0 ? null : durations.Average(),
            durations.Length == 0 ? null : durations[(int)Math.Ceiling(durations.Length * 0.95) - 1]);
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
