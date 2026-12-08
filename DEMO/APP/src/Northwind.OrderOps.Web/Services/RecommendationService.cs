using System.Diagnostics;
using Microsoft.Extensions.Caching.Memory;
using Northwind.OrderOps.Web.Domain;
using Northwind.OrderOps.Web.Features;
using Northwind.OrderOps.Web.Telemetry;

namespace Northwind.OrderOps.Web.Services;

/// <summary>
/// The dark-launched "customers also bought" ranking. When <c>DarkLaunchRecommendations</c> is on the ranking is
/// computed and measured (counter, candidate count, duration, trace span) but its result is intentionally thrown away,
/// so no page differs whether the flag is on or off.
/// </summary>
public sealed class RecommendationService(
    FeatureGate features,
    IOrderRepository orders,
    IMemoryCache cache,
    OrderOpsMetrics metrics,
    ILogger<RecommendationService> logger)
{
    public const int MaxCandidates = 4;

    private const string IndexKey = "recommendations.index";

    public async Task ShadowAsync(string surface, string? focusSku, CancellationToken cancellationToken = default)
    {
        if (!await features.UseAsync(FeatureNames.DarkLaunchRecommendations, cancellationToken))
        {
            return;
        }

        using var activity = OrderOpsTelemetry.Source.StartActivity("recommendations.shadow");
        var started = Stopwatch.GetTimestamp();

        var index = await GetIndexAsync(cancellationToken);
        var candidates = Rank(index, focusSku, MaxCandidates);
        var elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;

        var persona = features.Persona.Id;
        metrics.ShadowRecommendation(surface, persona, candidates.Count, elapsed);

        activity?.SetTag("orderops.recommendations.surface", surface);
        activity?.SetTag("orderops.recommendations.candidates", candidates.Count);
        logger.LogDebug("Shadow recommendations for {surface}: {candidateCount} candidates in {elapsedMs:F1} ms (not shown).", surface, candidates.Count, elapsed);
    }

    /// <summary>Items most often ordered together with <paramref name="focusSku"/>, or the best sellers when no SKU is given.</summary>
    public static IReadOnlyList<string> Rank(RecommendationIndex index, string? focusSku, int take)
    {
        ArgumentNullException.ThrowIfNull(index);

        if (!string.IsNullOrWhiteSpace(focusSku) && index.CoPurchases.TryGetValue(focusSku.Trim(), out var related) && related.Count > 0)
        {
            return related
                .OrderByDescending(pair => pair.Value)
                .ThenBy(pair => pair.Key, StringComparer.Ordinal)
                .Take(take)
                .Select(pair => pair.Key)
                .ToList();
        }

        return index.Popularity
            .Where(pair => !string.Equals(pair.Key, focusSku, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(pair => pair.Value)
            .ThenBy(pair => pair.Key, StringComparer.Ordinal)
            .Take(take)
            .Select(pair => pair.Key)
            .ToList();
    }

    public static RecommendationIndex BuildIndex(IEnumerable<Order> orders)
    {
        ArgumentNullException.ThrowIfNull(orders);

        var popularity = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var coPurchases = new Dictionary<string, Dictionary<string, int>>(StringComparer.OrdinalIgnoreCase);

        foreach (var order in orders.Where(order => !string.Equals(order.Status, OrderStatuses.Cancelled, StringComparison.OrdinalIgnoreCase)))
        {
            var skus = order.LineItems.Select(line => line.Sku).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

            foreach (var line in order.LineItems)
            {
                popularity[line.Sku] = popularity.GetValueOrDefault(line.Sku) + line.Quantity;
            }

            foreach (var sku in skus)
            {
                if (!coPurchases.TryGetValue(sku, out var related))
                {
                    coPurchases[sku] = related = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                }

                foreach (var other in skus.Where(other => !string.Equals(other, sku, StringComparison.OrdinalIgnoreCase)))
                {
                    related[other] = related.GetValueOrDefault(other) + 1;
                }
            }
        }

        return new RecommendationIndex(popularity, coPurchases);
    }

    private async Task<RecommendationIndex> GetIndexAsync(CancellationToken cancellationToken)
    {
        var index = await cache.GetOrCreateAsync(IndexKey, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(30);
            return BuildIndex(await orders.ListAsync(cancellationToken));
        });

        return index ?? new RecommendationIndex(new Dictionary<string, int>(), new Dictionary<string, Dictionary<string, int>>());
    }
}

public sealed record RecommendationIndex(
    IReadOnlyDictionary<string, int> Popularity,
    IReadOnlyDictionary<string, Dictionary<string, int>> CoPurchases);
