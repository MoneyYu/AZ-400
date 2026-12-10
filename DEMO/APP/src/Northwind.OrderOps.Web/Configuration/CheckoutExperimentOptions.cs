namespace Northwind.OrderOps.Web.Configuration;

public sealed class CheckoutExperimentOptions
{
    public const string SectionName = "CheckoutExperiment";
    public const string DefaultRunId = "q4-demo-01";

    public bool Enabled { get; set; }

    public string RunId { get; set; } = DefaultRunId;

    public string EffectiveRunId => string.IsNullOrWhiteSpace(RunId) ? DefaultRunId : RunId.Trim();
}
