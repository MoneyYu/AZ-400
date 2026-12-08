using Microsoft.AspNetCore.Mvc;
using Northwind.OrderOps.Web.Features;
using Northwind.OrderOps.Web.Models;

namespace Northwind.OrderOps.Web.Controllers;

[Route("flags")]
public sealed class FlagsController(FeatureGate features) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken) =>
        View(new FlagsViewModel(await features.MatrixAsync(cancellationToken), await features.SnapshotAsync(cancellationToken)));
}
