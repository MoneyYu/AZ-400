using Azure.Storage.Blobs;
using Contoso.eShop.Infrastructure;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;

namespace Contoso.eShop.Web.Services;

public static class DataProtectionSetup
{
    public static void AddEshopDataProtection(this IServiceCollection services, IConfiguration configuration)
    {
        var protection = services.AddDataProtection().SetApplicationName("Contoso.eShop");
        var connectionString = configuration["EShop:Storage:ConnectionString"];
        if (!string.IsNullOrWhiteSpace(connectionString))
        {
            var container = new BlobContainerClient(connectionString, "eshop-dataprotection");
            services.AddSingleton(container);
            services.AddHostedService<BlobKeyContainerInitializer>();
            protection.PersistKeysToAzureBlobStorage(container.GetBlobClient("keys.xml"));
            return;
        }

        services.AddOptions<KeyManagementOptions>().Configure<EshopDataPaths, ILoggerFactory>((options, paths, loggerFactory) =>
            options.XmlRepository = new FileSystemXmlRepository(new DirectoryInfo(Path.Combine(paths.StateDataPath, "keys")), loggerFactory));
    }
}

public sealed class BlobKeyContainerInitializer(BlobContainerClient container) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken) =>
        await container.CreateIfNotExistsAsync(cancellationToken: cancellationToken);

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
