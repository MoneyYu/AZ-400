namespace Contoso.eShop.Hosting;

public sealed class FeatureFlags(IConfiguration configuration)
{
    public static readonly string[] Names =
    [
        "FreeShippingBanner",
        "FlashSaleDiscount",
        "CheckoutV2Experiment",
        "DarkLaunchSimilarItems",
    ];

    public bool IsEnabled(string name, string? persona = null)
    {
        if (configuration.GetValue<bool>($"FeatureFlags:{name}"))
        {
            return true;
        }

        return !string.IsNullOrWhiteSpace(persona) &&
            configuration.GetSection($"FeatureTargets:{name}").GetChildren()
                .Any(child => string.Equals(child.Value, persona, StringComparison.OrdinalIgnoreCase));
    }

    public IReadOnlyDictionary<string, bool> Snapshot(string? persona = null) =>
        Names.ToDictionary(name => name, name => IsEnabled(name, persona), StringComparer.Ordinal);

    public bool ExperimentEnabled => configuration.GetValue<bool>("CheckoutExperiment:Enabled");

    public string ExperimentRunId =>
        string.IsNullOrWhiteSpace(configuration["CheckoutExperiment:RunId"])
            ? "checkout-q4-demo"
            : configuration["CheckoutExperiment:RunId"]!.Trim();
}
