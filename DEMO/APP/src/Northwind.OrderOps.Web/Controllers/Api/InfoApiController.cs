using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Northwind.OrderOps.Web.Configuration;
using Northwind.OrderOps.Web.Features;

namespace Northwind.OrderOps.Web.Controllers.Api;

/// <summary>Which build is running. The deployment scripts read <c>version</c>, <c>gitSha</c> and <c>slot</c> from here.</summary>
[ApiController]
[Route("api/info")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class InfoApiController(BuildInfo build, OrderOpsSettings settings, FeatureGate features, IOptionsMonitor<DiagnosticsOptions> diagnostics) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken cancellationToken)
    {
        var states = await features.SnapshotAsync(cancellationToken);

        return Ok(new
        {
            name = "Northwind OrderOps",
            version = build.Version,
            informationalVersion = build.InformationalVersion,
            gitSha = build.GitSha,
            commitSha = build.GitSha,
            sha = build.GitSha,
            gitShaShort = build.GitShaShort,
            slot = build.Slot,
            slotRole = build.Slot,
            environment = build.Environment,
            demoLabel = build.DemoLabel,
            pricing = new
            {
                version = build.PricingVersion,
                source = build.PricingSource,
                packageId = Northwind.Pricing.PricingInfo.PackageId,
                informationalVersion = Northwind.Pricing.PricingInfo.InformationalVersion,
            },
            features = states.Flags,
            persona = new { id = states.Persona.Id, name = states.Persona.DisplayName, label = states.Persona.Label },
            diagnostics = new { enabled = diagnostics.CurrentValue.IsEnabled },
            mode = new
            {
                storage = settings.UseAzureStorage ? "azure" : "local",
                appConfiguration = settings.UseAppConfiguration,
                azureMonitor = settings.UseAzureMonitor,
            },
        });
    }
}
