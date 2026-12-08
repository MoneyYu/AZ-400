using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Northwind.OrderOps.Web.Configuration;
using Northwind.OrderOps.Web.Models;
using Northwind.OrderOps.Web.Services;

namespace Northwind.OrderOps.Web.Controllers;

[Route("keyvault")]
public sealed class KeyVaultController(KeyVaultProbe probe, OrderOpsSettings settings, IOptionsMonitor<OrderOpsOptions> options) : Controller
{
    [HttpGet("")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Index(CancellationToken cancellationToken) =>
        View(new KeyVaultViewModel(await probe.GetStatusAsync(cancellationToken), settings.UseAppConfiguration, options.CurrentValue.SiteBanner));
}
