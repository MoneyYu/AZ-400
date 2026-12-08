using Microsoft.Extensions.Options;
using Northwind.OrderOps.Web.Configuration;
using Northwind.OrderOps.Web.Models;
using Northwind.OrderOps.Web.Telemetry;

namespace Northwind.OrderOps.Web.Services;

/// <param name="Kind"><c>none</c>, <c>delay</c>, <c>error</c> or <c>exception</c>.</param>
public sealed record SimulationPlan(string Kind, int DelayMs, int StatusCode, bool Fail, bool Throw);

public sealed class SimulatedFaultException(string message) : Exception(message);

/// <summary>
/// Turns the controls of <c>POST /api/diagnostics/simulate</c> into a bounded plan. The plan is stateless: it never
/// touches the health checks, so a simulated failure cannot make <c>/health/*</c> fail.
/// </summary>
public sealed class DiagnosticsSimulator(IOptionsMonitor<DiagnosticsOptions> options, OrderOpsMetrics metrics)
{
    public static readonly IReadOnlyList<int> AllowedStatusCodes = [400, 404, 408, 429, 500, 502, 503, 504];

    public static readonly IReadOnlyList<string> Faults = ["none", "error", "http500", "exception"];

    public bool Enabled => options.CurrentValue.IsEnabled;

    public int MaxDelayMs => options.CurrentValue.MaxDelayMs;

    /// <param name="request">What the caller asked for.</param>
    /// <param name="randomValue">A value in [0, 1) that decides <c>failureRate</c>; injectable for tests.</param>
    public ServiceResult<SimulationPlan> Plan(SimulationRequest? request, double randomValue)
    {
        request ??= new SimulationRequest();
        var errors = new Dictionary<string, string[]>();

        var fault = string.IsNullOrWhiteSpace(request.Fault) ? "none" : request.Fault.Trim().ToLowerInvariant();
        if (!Faults.Contains(fault))
        {
            errors["fault"] = [$"fault must be one of: {string.Join(", ", Faults)}."];
        }

        var delay = request.DelayMs ?? 0;
        if (delay < 0 || delay > MaxDelayMs)
        {
            errors["delayMs"] = [$"delayMs must be between 0 and {MaxDelayMs}."];
        }

        var status = fault == "http500" ? StatusCodes.Status500InternalServerError : request.StatusCode ?? StatusCodes.Status500InternalServerError;
        if (!AllowedStatusCodes.Contains(status))
        {
            errors["statusCode"] = [$"statusCode must be one of: {string.Join(", ", AllowedStatusCodes)}."];
        }

        var rate = request.FailureRate ?? 0;
        if (double.IsNaN(rate) || rate < 0 || rate > 1)
        {
            errors["failureRate"] = ["failureRate must be between 0 and 1."];
        }

        if (errors.Count > 0)
        {
            return ServiceResult<SimulationPlan>.Failure(errors);
        }

        var fail = fault is "error" or "http500" or "exception" || (rate > 0 && randomValue < rate);
        var thrown = fail && (fault == "exception" || request.ThrowException == true);
        var kind = fail ? (thrown ? "exception" : "error") : delay > 0 ? "delay" : "none";

        return ServiceResult<SimulationPlan>.Success(new SimulationPlan(kind, delay, status, fail, thrown));
    }

    public void Record(SimulationPlan plan)
    {
        if (plan.Kind != "none")
        {
            metrics.FaultSimulated(plan.Kind, plan.Fail ? plan.StatusCode : StatusCodes.Status200OK);
        }
    }

    public object Describe() => new
    {
        enabled = Enabled,
        maxDelayMs = MaxDelayMs,
        faults = Faults,
        statusCodes = AllowedStatusCodes,
        hint = Enabled
            ? "POST /api/diagnostics/simulate with { \"fault\": \"error\", \"delayMs\": 400 }."
            : "Set Diagnostics:Enabled=true (App Service setting Diagnostics__Enabled) to switch the simulation on.",
    };
}
