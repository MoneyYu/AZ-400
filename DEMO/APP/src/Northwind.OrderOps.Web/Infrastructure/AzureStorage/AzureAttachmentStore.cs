using System.Net;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Blobs.Specialized;
using Northwind.OrderOps.Web.Services;

namespace Northwind.OrderOps.Web.Infrastructure.AzureStorage;

/// <summary>
/// Attachments in one flat Blob container. The seed script uploads the sample files under their file names;
/// uploads from the app get a unique name and metadata (<c>source</c>, <c>originalname</c>, <c>uploadedby</c>).
/// </summary>
public sealed class AzureAttachmentStore(AzureStorageContext storage) : IAttachmentStore
{
    private const string UploadSource = "upload";

    public async Task<IReadOnlyList<AttachmentInfo>> ListAsync(CancellationToken cancellationToken = default)
    {
        var result = new List<AttachmentInfo>();

        try
        {
            await foreach (var blob in storage.Attachments.GetBlobsAsync(new GetBlobsOptions { Traits = BlobTraits.Metadata }, cancellationToken))
            {
                if (AttachmentRules.IsSafeName(blob.Name))
                {
                    result.Add(Describe(blob.Name, blob.Properties.ContentType, blob.Properties.ContentLength ?? 0, blob.Properties.LastModified, blob.Metadata));
                }
            }
        }
        catch (RequestFailedException ex) when (ex.Status == (int)HttpStatusCode.NotFound)
        {
            // Container not created yet.
        }

        return result
            .OrderBy(info => info.IsSample)
            .ThenByDescending(info => info.LastModified)
            .ThenBy(info => info.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task<AttachmentContent?> OpenAsync(string name, CancellationToken cancellationToken = default)
    {
        if (!AttachmentRules.IsSafeName(name))
        {
            return null;
        }

        try
        {
            var download = await storage.Attachments.GetBlobClient(name).DownloadStreamingAsync(cancellationToken: cancellationToken);
            var details = download.Value.Details;
            var info = Describe(name, details.ContentType, details.ContentLength, details.LastModified, details.Metadata);
            return new AttachmentContent(download.Value.Content, info);
        }
        catch (RequestFailedException ex) when (ex.Status == (int)HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task<AttachmentInfo> SaveAsync(AttachmentUpload upload, CancellationToken cancellationToken = default)
    {
        var options = new BlobUploadOptions
        {
            HttpHeaders = new BlobHttpHeaders { ContentType = upload.ContentType },
            Metadata = new Dictionary<string, string>
            {
                ["source"] = UploadSource,
                ["originalname"] = Uri.EscapeDataString(upload.OriginalName),
                ["uploadedby"] = Uri.EscapeDataString(upload.UploadedBy ?? string.Empty),
            },
            Conditions = new BlobRequestConditions { IfNoneMatch = ETag.All },
        };

        var blob = storage.Attachments.GetBlobClient(upload.StoredName);
        try
        {
            await blob.UploadAsync(upload.Content, options, cancellationToken);
        }
        catch (RequestFailedException ex) when (ex.Status == (int)HttpStatusCode.NotFound)
        {
            await storage.Attachments.CreateIfNotExistsAsync(cancellationToken: cancellationToken);
            upload.Content.Position = 0;
            await blob.UploadAsync(upload.Content, options, cancellationToken);
        }

        var properties = (await blob.GetPropertiesAsync(cancellationToken: cancellationToken)).Value;
        return Describe(upload.StoredName, properties.ContentType, properties.ContentLength, properties.LastModified, properties.Metadata);
    }

    private static AttachmentInfo Describe(string name, string? contentType, long length, DateTimeOffset? modified, IDictionary<string, string>? metadata)
    {
        if (string.IsNullOrWhiteSpace(contentType) || contentType == "application/octet-stream")
        {
            AttachmentRules.TryGetContentType(name, out contentType);
        }

        string? original = null;
        var isSample = true;
        if (metadata is not null)
        {
            isSample = !(metadata.TryGetValue("source", out var source) && source == UploadSource);
            if (metadata.TryGetValue("originalname", out var encoded) && !string.IsNullOrEmpty(encoded))
            {
                original = Uri.UnescapeDataString(encoded);
            }
        }

        return new AttachmentInfo(name, contentType!, length, modified, original, isSample);
    }
}
