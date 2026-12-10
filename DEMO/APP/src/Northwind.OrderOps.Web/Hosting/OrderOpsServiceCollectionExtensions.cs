using System.Diagnostics;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.FeatureManagement;
using Microsoft.FeatureManagement.FeatureFilters;
using Northwind.OrderOps.Web.Configuration;
using Northwind.OrderOps.Web.Features;
using Northwind.OrderOps.Web.Health;
using Northwind.OrderOps.Web.Infrastructure.AzureStorage;
using Northwind.OrderOps.Web.Infrastructure.Local;
using Northwind.OrderOps.Web.Services;
using Northwind.OrderOps.Web.Telemetry;

namespace Northwind.OrderOps.Web.Hosting;

public static class OrderOpsServiceCollectionExtensions
{
    public const string DataProtectionApplicationName = "Northwind.OrderOps";

    /// <summary>
    /// Registers the application. The settings are read again from the final configuration when the container is
    /// built, so a host (or a test) can still change them after this call; <paramref name="bootSettings"/> only
    /// decides the few things that must be wired up front (shared Data Protection keys).
    /// </summary>
    public static IServiceCollection AddOrderOps(this IServiceCollection services, OrderOpsSettings bootSettings)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(bootSettings);

        services.AddOptions<OrderOpsOptions>().BindConfiguration(OrderOpsOptions.SectionName);
        services.AddOptions<DiagnosticsOptions>().BindConfiguration(DiagnosticsOptions.SectionName);
        services.AddOptions<CheckoutExperimentOptions>().BindConfiguration(CheckoutExperimentOptions.SectionName);

        services.AddSingleton(sp => OrderOpsSettings.From(sp.GetRequiredService<IConfiguration>()));
        services.AddSingleton(sp => BuildInfo.Create(sp.GetRequiredService<IConfiguration>(), sp.GetRequiredService<IHostEnvironment>().EnvironmentName));
        services.TryAddSingleton(TimeProvider.System);
        services.AddMemoryCache();
        services.AddHttpContextAccessor();
        services.AddSingleton<OrderOpsMetrics>();

        AddStorage(services);
        AddDomainServices(services);
        AddFeatureFlags(services);
        AddDataProtection(services, bootSettings);

        services.AddHealthChecks()
            .AddCheck<StorageHealthCheck>("storage", tags: [HealthResponses.ReadyTag])
            .AddCheck<CatalogHealthCheck>("catalog", tags: [HealthResponses.ReadyTag]);

        services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
            context.ProblemDetails.Extensions["traceId"] = Activity.Current?.TraceId.ToString() ?? context.HttpContext.TraceIdentifier);

        services.AddControllersWithViews(options => options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute()))
            .AddJsonOptions(json =>
            {
                json.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
                json.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
            });

        return services;
    }

    private static void AddStorage(IServiceCollection services)
    {
        services.AddSingleton<SampleDataLocator>();
        services.AddSingleton<LocalDataPaths>();
        services.AddSingleton<AzureStorageContext>();

        AddStorageBacked<ICatalogRepository, LocalCatalogRepository, AzureCatalogRepository>(services);
        AddStorageBacked<IOrderRepository, LocalOrderRepository, AzureOrderRepository>(services);
        AddStorageBacked<IAttachmentStore, LocalAttachmentStore, AzureAttachmentStore>(services);
        AddStorageBacked<IStorageProbe, LocalStorageProbe, AzureStorageProbe>(services);

        services.AddHostedService<AzureStorageInitializer>();
    }

    // Local files or Azure Storage, decided from the final configuration the first time the service is needed.
    private static void AddStorageBacked<TService, TLocal, TAzure>(IServiceCollection services)
        where TService : class
        where TLocal : class, TService
        where TAzure : class, TService =>
        services.AddSingleton<TService>(sp => sp.GetRequiredService<OrderOpsSettings>().UseAzureStorage
            ? ActivatorUtilities.CreateInstance<TAzure>(sp)
            : ActivatorUtilities.CreateInstance<TLocal>(sp));

    private static void AddDomainServices(IServiceCollection services)
    {
        services.AddSingleton<CatalogService>();
        services.AddSingleton<AttachmentService>();
        services.AddSingleton<DiagnosticsSimulator>();
        services.AddSingleton<ISecretLookup, KeyVaultSecretLookup>();
        services.AddSingleton<KeyVaultProbe>();
        services.AddSingleton<CheckoutExperimentSummary>();

        // These depend on the feature flags, which are evaluated per request (the persona), so they live per request too.
        services.AddScoped<FeatureGate>();
        services.AddScoped<OrderService>();
        services.AddScoped<RecommendationService>();
        services.AddScoped<CheckoutExperiment>();
    }

    private static void AddFeatureFlags(IServiceCollection services)
    {
        services.AddFeatureManagement().WithTargeting<DemoTargetingContextAccessor>();

        // alice and bob are plain user ids; the audience of the flag decides by hashing them.
        services.Configure<TargetingEvaluationOptions>(options => options.IgnoreCase = true);
    }

    private static void AddDataProtection(IServiceCollection services, OrderOpsSettings bootSettings)
    {
        var dataProtection = services.AddDataProtection().SetApplicationName(DataProtectionApplicationName);

        if (bootSettings.UseAzureStorage)
        {
            // Every instance and slot shares one key ring, so a form opened on one instance can be posted to another.
            dataProtection.PersistKeysToAzureBlobStorage(new AzureStorageContext(bootSettings).DataProtectionKeys);
            return;
        }

        services.AddOptions<KeyManagementOptions>().Configure<LocalDataPaths, ILoggerFactory>((options, paths, loggerFactory) =>
            options.XmlRepository = new FileSystemXmlRepository(new DirectoryInfo(paths.Keys), loggerFactory));
    }
}
