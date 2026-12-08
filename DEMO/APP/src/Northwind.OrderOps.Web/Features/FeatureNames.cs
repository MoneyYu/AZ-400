namespace Northwind.OrderOps.Web.Features;

/// <summary>The feature flags of the lab. The names are the keys used in Azure App Configuration.</summary>
public static class FeatureNames
{
    public const string BulkDiscountCalculator = nameof(BulkDiscountCalculator);
    public const string ExpressCheckoutUI = nameof(ExpressCheckoutUI);
    public const string DarkLaunchRecommendations = nameof(DarkLaunchRecommendations);

    public static IReadOnlyList<string> All { get; } = [BulkDiscountCalculator, ExpressCheckoutUI, DarkLaunchRecommendations];

    public static FeatureInfo Describe(string feature) => feature switch
    {
        BulkDiscountCalculator => new FeatureInfo(
            feature,
            "Bulk discount",
            "Volume tiers from Northwind.Pricing (3% from 10 units up to 15% from 100, capped by OrderOps:MaxBulkDiscountPercent). Changes every order total.",
            "Order totals"),
        ExpressCheckoutUI => new FeatureInfo(
            feature,
            "Express checkout",
            "One-page checkout: prefilled customer, quick-add grid, live total and a one-click place button. The classic flow stays a form with a review step.",
            "New order page, catalog quick-add, header badge"),
        DarkLaunchRecommendations => new FeatureInfo(
            feature,
            "Dark launch: recommendations",
            "Computes shadow \"ordered together\" suggestions and reports them as metrics. Nothing is rendered; look in Application Insights.",
            "Telemetry only (orderops.recommendations.shadow)"),
        _ => new FeatureInfo(feature, feature, string.Empty, string.Empty),
    };
}

/// <param name="Name">Flag key.</param>
/// <param name="Title">Short label for tables and chips.</param>
/// <param name="Description">What the flag changes.</param>
/// <param name="Effect">Where a trainee can see it.</param>
public sealed record FeatureInfo(string Name, string Title, string Description, string Effect);
