using Microsoft.AspNetCore.Mvc;
using Northwind.OrderOps.Web.Services;

namespace Northwind.OrderOps.Web.Controllers.Api;

[ApiController]
[Route("api/experiments")]
public sealed class ExperimentsApiController(CheckoutExperiment experiment) : ControllerBase
{
    [HttpGet("summary")]
    public ActionResult<CheckoutExperimentReport> Summary() => Ok(experiment.Snapshot());
}
