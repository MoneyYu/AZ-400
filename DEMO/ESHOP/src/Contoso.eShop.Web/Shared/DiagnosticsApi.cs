using Contoso.eShop.Core;
using Contoso.eShop.Infrastructure;
using System.Text.Json;

namespace Contoso.eShop.Hosting;

public sealed record SimulationRequest(string? Fault, int? DelayMs, int? StatusCode);

public static class DiagnosticsApi
{
    public static void MapEshopDiagnostics(this WebApplication app)
    {
        app.MapGet("/api/info", (HttpContext context, BuildInfo build, FeatureFlags flags, IEshopStore store) => Results.Ok(new
        {
            appName = "Contoso eShop",
            version = build.Version,
            informationalVersion = build.InformationalVersion,
            gitSha = build.GitSha,
            slotRole = build.SlotRole,
            pricingSource = build.PricingSource,
            pricingVersion = build.PricingVersion,
            storageMode = store is AzureStorageStore ? "azure" : "local",
            persona = Personas.Current(context),
            featureFlags = flags.Snapshot(Personas.Current(context)),
            experimentMode = new { enabled = flags.ExperimentEnabled, runId = flags.ExperimentRunId },
        }));

        app.MapGet("/api/experiments/summary", (FeatureFlags flags, ExperimentSummary summary) =>
            Results.Ok(summary.Snapshot(flags.ExperimentEnabled, flags.ExperimentRunId)));

        app.MapGet("/api/diagnostics/simulate", async (HttpContext context, IConfiguration configuration, CancellationToken cancellationToken) =>
        {
            if (!configuration.GetValue<bool>("Diagnostics:EnableSimulation"))
            {
                return Results.NotFound();
            }

            var query = context.Request.Query;
            if (!TryParseOptionalInt(query["delayMs"], out var delay) || !TryParseOptionalInt(query["statusCode"], out var status))
            {
                return Results.BadRequest();
            }

            return await SimulateAsync(new SimulationRequest(query["fault"], delay, status), configuration, cancellationToken);
        });
        app.MapPost("/api/diagnostics/simulate", async (HttpContext context, IConfiguration configuration, CancellationToken cancellationToken) =>
        {
            if (!configuration.GetValue<bool>("Diagnostics:EnableSimulation"))
            {
                return Results.NotFound();
            }

            try
            {
                var request = await context.Request.ReadFromJsonAsync<SimulationRequest>(cancellationToken);
                return request is null ? Results.BadRequest() : await SimulateAsync(request, configuration, cancellationToken);
            }
            catch (Exception exception) when (exception is JsonException or BadHttpRequestException or InvalidOperationException or NotSupportedException)
            {
                return Results.BadRequest();
            }
        }).Accepts<SimulationRequest>("application/json");
    }

    private static bool TryParseOptionalInt(string? text, out int? number)
    {
        number = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        if (!int.TryParse(text, out var parsed))
        {
            return false;
        }

        number = parsed;
        return true;
    }

    private static async Task<IResult> SimulateAsync(SimulationRequest request, IConfiguration configuration, CancellationToken cancellationToken)
    {
        if (!configuration.GetValue<bool>("Diagnostics:EnableSimulation"))
        {
            return Results.NotFound();
        }

        var fault = request.Fault?.Trim().ToLowerInvariant();
        var delay = request.DelayMs ?? 0;
        var status = fault == "http500" ? 500 : request.StatusCode ?? 200;
        if (fault is not (null or "" or "http500") || delay is < 0 or > 5000 || status is < 200 or > 599)
        {
            return Results.BadRequest();
        }

        if (delay > 0)
        {
            await Task.Delay(delay, cancellationToken);
        }

        return status == 200 ? Results.Ok(new { simulated = true, delayMs = delay }) : Results.StatusCode(status);
    }
}
