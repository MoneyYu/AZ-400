using Microsoft.AspNetCore.Mvc;
using Northwind.OrderOps.Web.Models;
using Northwind.OrderOps.Web.Services;

namespace Northwind.OrderOps.Web.Controllers;

[Route("diagnostics")]
public sealed class DiagnosticsController(DiagnosticsSimulator simulator) : Controller
{
    [HttpGet("")]
    public IActionResult Index() =>
        View(new DiagnosticsViewModel(simulator.Enabled, simulator.MaxDelayMs, DiagnosticsSimulator.Faults, DiagnosticsSimulator.AllowedStatusCodes));
}
