using Contoso.eShop.Hosting;
using Contoso.eShop.Web.Models;
using Microsoft.AspNetCore.Mvc;

namespace Contoso.eShop.Web.Controllers;

public sealed class ExperimentsController(FeatureFlags flags, ExperimentSummary summary) : Controller
{
    [HttpGet("/Experiments")]
    public IActionResult Index()
    {
        var persona = Personas.Current(HttpContext);
        return View(new ExperimentDashboardPage(summary.Snapshot(flags.ExperimentEnabled, flags.ExperimentRunId),
            flags.Snapshot(persona), persona));
    }
}
