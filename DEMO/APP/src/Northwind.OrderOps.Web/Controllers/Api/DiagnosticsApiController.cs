using Microsoft.AspNetCore.Mvc;
using Northwind.OrderOps.Web.Models;
using Northwind.OrderOps.Web.Services;

namespace Northwind.OrderOps.Web.Controllers.Api;

/// <summary>
/// Classroom fault injection: bounded delays and errors for the monitoring demos. Off unless
/// <c>Diagnostics:Enabled</c> is true. It keeps no state and never touches <c>/health/*</c>.
/// </summary>
[ApiController]
[Route("api/diagnostics")]
[IgnoreAntiforgeryToken]
public sealed class DiagnosticsApiController(DiagnosticsSimulator simulator, ILogger<DiagnosticsApiController> logger) : ControllerBase
{
    [HttpGet("status")]
    public IActionResult Status() => Ok(simulator.Describe());

    [HttpPost("simulate")]
    public Task<IActionResult> Post([FromBody] SimulationRequest? request, CancellationToken cancellationToken) => RunAsync(request, cancellationToken);

    [HttpGet("simulate")]
    public Task<IActionResult> Get([FromQuery] SimulationRequest request, CancellationToken cancellationToken) => RunAsync(request, cancellationToken);

    private async Task<IActionResult> RunAsync(SimulationRequest? request, CancellationToken cancellationToken)
    {
        if (!simulator.Enabled)
        {
            return NotFound(new ProblemDetails
            {
                Title = "Diagnostics are disabled",
                Detail = "Set Diagnostics:Enabled=true to use the simulation endpoint.",
                Status = StatusCodes.Status404NotFound,
            });
        }

        var planned = simulator.Plan(request, Random.Shared.NextDouble());
        if (!planned.Succeeded)
        {
            return ValidationProblem(new ValidationProblemDetails(planned.Errors.ToDictionary(pair => pair.Key, pair => pair.Value)));
        }

        var plan = planned.Value;
        if (plan.DelayMs > 0)
        {
            await Task.Delay(plan.DelayMs, cancellationToken);
        }

        simulator.Record(plan);

        if (plan.Throw)
        {
            logger.LogWarning("Simulated exception after {delayMs} ms.", plan.DelayMs);
            throw new SimulatedFaultException("Simulated failure requested through /api/diagnostics/simulate.");
        }

        if (plan.Fail)
        {
            logger.LogWarning("Simulated HTTP {statusCode} after {delayMs} ms.", plan.StatusCode, plan.DelayMs);
            return Problem(title: "Simulated failure", detail: "Requested through /api/diagnostics/simulate.", statusCode: plan.StatusCode);
        }

        return Ok(new { simulated = plan.Kind, delayMs = plan.DelayMs, result = "ok" });
    }
}
