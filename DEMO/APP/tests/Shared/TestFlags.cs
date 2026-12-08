namespace Northwind.OrderOps.Tests;

/// <summary>
/// Feature flag definitions for tests, written in the schema of <c>featureflags.local.json</c> and Azure App Configuration.
/// The defaults are the flags as they ship: Bulk off, DarkLaunch on, and Express on for the user <c>beta</c>, the group
/// <c>Beta</c> and 50% of everybody else.
/// </summary>
internal sealed record TestFlags(bool Bulk = false, bool Express = true, int ExpressPercentage = 50, bool DarkLaunch = true)
{
    private const string Prefix = "feature_management:feature_flags";

    public Dictionary<string, string?> ToConfiguration()
    {
        const string filter = $"{Prefix}:1:conditions:client_filters:0";

        return new Dictionary<string, string?>
        {
            [$"{Prefix}:0:id"] = "BulkDiscountCalculator",
            [$"{Prefix}:0:enabled"] = Text(Bulk),

            [$"{Prefix}:1:id"] = "ExpressCheckoutUI",
            [$"{Prefix}:1:enabled"] = Text(Express),
            [$"{filter}:name"] = "Microsoft.Targeting",
            [$"{filter}:parameters:Audience:Users:0"] = "beta",
            [$"{filter}:parameters:Audience:Groups:0:Name"] = "Beta",
            [$"{filter}:parameters:Audience:Groups:0:RolloutPercentage"] = "100",
            [$"{filter}:parameters:Audience:DefaultRolloutPercentage"] = ExpressPercentage.ToString(System.Globalization.CultureInfo.InvariantCulture),

            [$"{Prefix}:2:id"] = "DarkLaunchRecommendations",
            [$"{Prefix}:2:enabled"] = Text(DarkLaunch),
        };
    }

    private static string Text(bool value) => value ? "true" : "false";
}
