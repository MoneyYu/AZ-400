using Contoso.eShop.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Contoso.eShop.Infrastructure;

public static class InfrastructureRegistration
{
    public static IServiceCollection AddEshopInfrastructure(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        var paths = EshopDataPaths.FromConfiguration(configuration, environment);
        var connectionString = configuration["EShop:Storage:ConnectionString"];
        services.AddSingleton(paths);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            services.AddSingleton<IEshopStore>(_ => new LocalJsonStore(paths.SeedDirectory, paths.StateDataPath));
        }
        else
        {
            services.AddSingleton<IEshopStore>(_ => new AzureStorageStore(paths.SeedDirectory, connectionString));
        }

        return services;
    }
}
