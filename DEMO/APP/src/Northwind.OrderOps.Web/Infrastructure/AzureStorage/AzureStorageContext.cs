using Azure.Core;
using Azure.Data.Tables;
using Azure.Identity;
using Azure.Storage.Blobs;
using Northwind.OrderOps.Web.Configuration;

namespace Northwind.OrderOps.Web.Infrastructure.AzureStorage;

/// <summary>
/// The Blob container and the two Tables, created from the storage connection string (account key, allowed in this lab)
/// or, optionally, from an account name plus <c>DefaultAzureCredential</c> (managed identity).
/// </summary>
public sealed class AzureStorageContext
{
    public AzureStorageContext(OrderOpsSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        // Short timeouts keep a wrong setting from hanging the pages for minutes.
        var blobOptions = new BlobClientOptions { Retry = { MaxRetries = 2, NetworkTimeout = TimeSpan.FromSeconds(10), Mode = RetryMode.Exponential } };
        var tableOptions = new TableClientOptions { Retry = { MaxRetries = 2, NetworkTimeout = TimeSpan.FromSeconds(10), Mode = RetryMode.Exponential } };

        BlobServiceClient blobs;
        TableServiceClient tables;

        if (!string.IsNullOrWhiteSpace(settings.StorageConnectionString))
        {
            blobs = new BlobServiceClient(settings.StorageConnectionString, blobOptions);
            tables = new TableServiceClient(settings.StorageConnectionString, tableOptions);
        }
        else
        {
            var account = settings.StorageAccountName!;
            var credential = new DefaultAzureCredential();
            blobs = new BlobServiceClient(new Uri($"https://{account}.blob.core.windows.net"), credential, blobOptions);
            tables = new TableServiceClient(new Uri($"https://{account}.table.core.windows.net"), credential, tableOptions);
        }

        AccountName = blobs.AccountName;
        Attachments = blobs.GetBlobContainerClient(settings.BlobContainer);
        DataProtectionContainer = blobs.GetBlobContainerClient(DataProtectionContainerName);
        DataProtectionKeys = DataProtectionContainer.GetBlobClient("keys.xml");
        Orders = tables.GetTableClient(settings.OrdersTable);
        Products = tables.GetTableClient(settings.ProductsTable);
    }

    public const string DataProtectionContainerName = "dataprotection";

    public string AccountName { get; }

    public BlobContainerClient Attachments { get; }

    /// <summary>Holds the shared Data Protection key ring so every instance and slot accepts the same antiforgery tokens.</summary>
    public BlobContainerClient DataProtectionContainer { get; }

    public BlobClient DataProtectionKeys { get; }

    public TableClient Orders { get; }

    public TableClient Products { get; }
}
