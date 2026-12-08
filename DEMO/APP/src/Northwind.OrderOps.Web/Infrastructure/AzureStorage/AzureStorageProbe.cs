using Azure;
using Azure.Data.Tables;
using Northwind.OrderOps.Web.Configuration;
using Northwind.OrderOps.Web.Services;

namespace Northwind.OrderOps.Web.Infrastructure.AzureStorage;

/// <summary>Reachability and credentials of the storage account, as shown by /health/ready.</summary>
public sealed class AzureStorageProbe(AzureStorageContext storage) : IStorageProbe
{
    public string Kind => "azure";

    public string Description => $"Azure Storage account {storage.AccountName}";

    public async Task<StorageCheck> CheckAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));

            // A missing container or table still proves that the account is reachable and the key is accepted.
            await storage.Attachments.ExistsAsync(timeout.Token);
            await foreach (var _ in storage.Orders.QueryAsync<TableEntity>(select: ["RowKey"], maxPerPage: 1, cancellationToken: timeout.Token))
            {
                break;
            }

            return new StorageCheck(true, $"{Description} is reachable.");
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return new StorageCheck(true, $"{Description} is reachable; the container or table is created on first use.");
        }
        catch (RequestFailedException ex)
        {
            return new StorageCheck(false, $"{Description} rejected the request: HTTP {ex.Status} {ex.ErrorCode}.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return new StorageCheck(false, $"{Description} could not be reached: {ex.GetType().Name}.");
        }
    }
}

/// <summary>Creates the container and tables once at startup. Failures are logged; the readiness check reports them.</summary>
public sealed class AzureStorageInitializer(IServiceProvider services, ILogger<AzureStorageInitializer> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!services.GetRequiredService<OrderOpsSettings>().UseAzureStorage)
        {
            return;
        }

        try
        {
            var storage = services.GetRequiredService<AzureStorageContext>();
            await storage.DataProtectionContainer.CreateIfNotExistsAsync(cancellationToken: stoppingToken);
            await storage.Attachments.CreateIfNotExistsAsync(cancellationToken: stoppingToken);
            await storage.Orders.CreateIfNotExistsAsync(stoppingToken);
            await storage.Products.CreateIfNotExistsAsync(stoppingToken);
            logger.LogInformation("Azure storage is ready: container {Container}, tables {Orders} and {Products}.", storage.Attachments.Name, storage.Orders.Name, storage.Products.Name);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            logger.LogWarning("Azure storage could not be prepared ({ExceptionType}). /health/ready reports the details.", ex.GetType().Name);
        }
    }
}
