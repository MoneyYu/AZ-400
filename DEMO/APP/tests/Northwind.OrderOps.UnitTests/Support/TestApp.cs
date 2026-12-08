using System.Diagnostics.Metrics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.FeatureManagement;
using Microsoft.FeatureManagement.FeatureFilters;
using Northwind.OrderOps.Web.Telemetry;

namespace Northwind.OrderOps.UnitTests.Support;

/// <summary>
/// The services of the app wired like <c>AddOrderOps</c> does it (real feature management, targeting by persona, real
/// pricing), with in-memory storage and a clock the test controls.
/// </summary>
internal sealed class TestApp : IDisposable
{
    private readonly ServiceProvider _provider;
    private readonly StubHttpContextAccessor _accessor = new();

    private TestApp(IConfigurationRoot configuration, ManualClock clock, InMemoryCatalogRepository catalog, InMemoryOrderRepository orders, InMemoryAttachmentStore attachments)
    {
        Configuration = configuration;
        Clock = clock;
        Catalog = catalog;
        Orders = orders;
        Attachments = attachments;

        var services = new ServiceCollection();
        services.AddLogging(logging => logging.AddFakeLogging());
        services.AddMetrics();
        services.AddMemoryCache();
        services.AddSingleton<IConfiguration>(configuration);
        services.Configure<OrderOpsOptions>(configuration.GetSection(OrderOpsOptions.SectionName));
        services.Configure<DiagnosticsOptions>(configuration.GetSection(DiagnosticsOptions.SectionName));
        services.AddSingleton<TimeProvider>(clock);
        services.AddSingleton<IHttpContextAccessor>(_accessor);
        services.AddSingleton(OrderOpsSettings.From(configuration));
        services.AddSingleton(BuildInfo.Create(configuration, "Test"));
        services.AddSingleton<OrderOpsMetrics>();

        services.AddSingleton<ICatalogRepository>(catalog);
        services.AddSingleton<IOrderRepository>(orders);
        services.AddSingleton<IAttachmentStore>(attachments);
        services.AddSingleton<CatalogService>();
        services.AddSingleton<AttachmentService>();
        services.AddSingleton<DiagnosticsSimulator>();
        services.AddScoped<FeatureGate>();
        services.AddScoped<OrderService>();
        services.AddScoped<RecommendationService>();

        services.AddFeatureManagement().WithTargeting<DemoTargetingContextAccessor>();
        services.Configure<TargetingEvaluationOptions>(options => options.IgnoreCase = true);

        _provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }

    public IConfigurationRoot Configuration { get; }

    public ManualClock Clock { get; }

    public InMemoryCatalogRepository Catalog { get; }

    public InMemoryOrderRepository Orders { get; }

    public InMemoryAttachmentStore Attachments { get; }

    public IServiceProvider Services => _provider;

    public FakeLogCollector Logs => _provider.GetFakeLogCollector();

    public static TestApp Create(
        TestFlags? flags = null,
        IReadOnlyDictionary<string, string?>? settings = null,
        IEnumerable<CatalogItem>? catalog = null,
        IEnumerable<Order>? orders = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection((flags ?? new TestFlags()).ToConfiguration())
            .AddInMemoryCollection(settings ?? new Dictionary<string, string?>())
            .Build();

        return new TestApp(
            configuration,
            new ManualClock(new DateTimeOffset(2026, 3, 2, 10, 30, 0, TimeSpan.Zero)),
            new InMemoryCatalogRepository(catalog ?? Sample.Catalog()),
            new InMemoryOrderRepository(orders),
            new InMemoryAttachmentStore());
    }

    /// <summary>A request scope for one persona, as the middleware would set it up (<c>?persona=</c>).</summary>
    public PersonaScope As(string persona)
    {
        var context = new DefaultHttpContext();
        context.Request.QueryString = new QueryString($"?persona={persona}");
        _accessor.HttpContext = context;
        return new PersonaScope(_provider.CreateScope());
    }

    public MetricCollector<T> Collect<T>(string instrument)
        where T : struct =>
        new(_provider.GetRequiredService<IMeterFactory>(), OrderOpsTelemetry.Name, instrument);

    public void Dispose() => _provider.Dispose();
}

internal sealed class PersonaScope(IServiceScope scope) : IDisposable
{
    public OrderService Orders => scope.ServiceProvider.GetRequiredService<OrderService>();

    public FeatureGate Gate => scope.ServiceProvider.GetRequiredService<FeatureGate>();

    public RecommendationService Recommendations => scope.ServiceProvider.GetRequiredService<RecommendationService>();

    public void Dispose() => scope.Dispose();
}

internal sealed class StubHttpContextAccessor : IHttpContextAccessor
{
    public HttpContext? HttpContext { get; set; }
}
