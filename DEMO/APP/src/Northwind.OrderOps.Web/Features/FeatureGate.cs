using Microsoft.FeatureManagement;
using Microsoft.FeatureManagement.FeatureFilters;
using Northwind.OrderOps.Web.Telemetry;

namespace Northwind.OrderOps.Web.Features;

/// <summary>Which flags are on for the current persona; shown in the header and footer.</summary>
public sealed record FeatureStates(DemoPersona Persona, IReadOnlyDictionary<string, bool> Flags)
{
    public bool IsEnabled(string feature) => Flags.TryGetValue(feature, out var enabled) && enabled;

    public bool Express => IsEnabled(FeatureNames.ExpressCheckoutUI);

    public bool BulkDiscount => IsEnabled(FeatureNames.BulkDiscountCalculator);

    public bool DarkLaunch => IsEnabled(FeatureNames.DarkLaunchRecommendations);
}

/// <param name="DefaultPercentage">The default rollout percentage of the targeting filter, when the flag has one.</param>
/// <param name="Users">User ids named in the audience.</param>
/// <param name="Groups">Groups named in the audience, with their rollout percentage.</param>
public sealed record FlagRollout(double? DefaultPercentage, IReadOnlyList<string> Users, IReadOnlyList<string> Groups)
{
    public static FlagRollout None { get; } = new(null, [], []);

    public bool IsTargeted => DefaultPercentage is not null || Users.Count > 0 || Groups.Count > 0;
}

public sealed record FlagCell(DemoPersona Persona, bool Enabled);

public sealed record FlagRow(FeatureInfo Info, FlagRollout Rollout, IReadOnlyList<FlagCell> Cells);

/// <summary>
/// One door to the feature flags. <see cref="IsEnabledAsync"/> asks without leaving a trace (for headers and chips);
/// <see cref="UseAsync"/> is for code that actually branches on a flag and records a metric and a log line, which is what
/// the Application Insights queries count.
/// </summary>
public sealed class FeatureGate(
    IVariantFeatureManagerSnapshot snapshot,
    IVariantFeatureManager manager,
    IFeatureDefinitionProvider definitions,
    IHttpContextAccessor httpContextAccessor,
    OrderOpsMetrics metrics,
    ILogger<FeatureGate> logger)
{
    public DemoPersona Persona => httpContextAccessor.HttpContext is { } context ? DemoPersonas.Resolve(context) : DemoPersonas.Default;

    public ValueTask<bool> IsEnabledAsync(string feature, CancellationToken cancellationToken = default) =>
        snapshot.IsEnabledAsync(feature, cancellationToken);

    /// <summary>Evaluates a flag that decides a code path and records the evaluation.</summary>
    public async Task<bool> UseAsync(string feature, CancellationToken cancellationToken = default)
    {
        var enabled = await IsEnabledAsync(feature, cancellationToken);
        var persona = Persona.Id;

        metrics.FeatureEvaluated(feature, enabled, persona);

        // The lower-case placeholder names become customDimensions.feature / enabled / persona, which the KQL queries read.
        logger.LogInformation("Feature flag {feature} evaluated to {enabled} for persona {persona}", feature, enabled, persona);
        return enabled;
    }

    public async Task<FeatureStates> SnapshotAsync(CancellationToken cancellationToken = default)
    {
        var flags = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var feature in FeatureNames.All)
        {
            flags[feature] = await IsEnabledAsync(feature, cancellationToken);
        }

        return new FeatureStates(Persona, flags);
    }

    /// <summary>Every flag for every persona, evaluated with the real targeting filter.</summary>
    public async Task<IReadOnlyList<FlagRow>> MatrixAsync(CancellationToken cancellationToken = default)
    {
        var rows = new List<FlagRow>();
        foreach (var feature in FeatureNames.All)
        {
            var cells = new List<FlagCell>();
            foreach (var persona in DemoPersonas.All)
            {
                var enabled = await manager.IsEnabledAsync(feature, persona.ToTargetingContext(), cancellationToken);
                cells.Add(new FlagCell(persona, enabled));
            }

            rows.Add(new FlagRow(FeatureNames.Describe(feature), await DescribeRolloutAsync(feature), cells));
        }

        return rows;
    }

    private async Task<FlagRollout> DescribeRolloutAsync(string feature)
    {
        var definition = await definitions.GetFeatureDefinitionAsync(feature);
        var filter = definition?.EnabledFor?.FirstOrDefault(candidate =>
            candidate.Name is "Microsoft.Targeting" or "Targeting");

        if (filter?.Parameters is null)
        {
            return FlagRollout.None;
        }

        var audience = filter.Parameters.GetSection("Audience");
        double? percentage = double.TryParse(audience["DefaultRolloutPercentage"], System.Globalization.CultureInfo.InvariantCulture, out var parsed) ? parsed : null;
        var users = audience.GetSection("Users").GetChildren().Select(child => child.Value).OfType<string>().ToList();
        var groups = audience.GetSection("Groups").GetChildren()
            .Select(child => $"{child["Name"]} ({child["RolloutPercentage"]}%)")
            .ToList();

        return new FlagRollout(percentage, users, groups);
    }
}
