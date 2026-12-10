using Microsoft.AspNetCore.Mvc;
using Northwind.OrderOps.Web.Features;
using Northwind.OrderOps.Web.Models;
using Northwind.OrderOps.Web.Services;

namespace Northwind.OrderOps.Web.Controllers;

[Route("flags")]
public sealed class FlagsController(FeatureGate features, CheckoutExperiment experiment) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken) =>
        View(new FlagsViewModel(await features.MatrixAsync(cancellationToken), await features.SnapshotAsync(cancellationToken), experiment.Snapshot()));
}
