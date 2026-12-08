using Microsoft.Extensions.Options;
using Northwind.OrderOps.Web.Configuration;
using Northwind.OrderOps.Web.Telemetry;

namespace Northwind.OrderOps.Web.Services;

/// <summary>Checks an upload (size, extension, leading bytes), gives it a safe unique name and hands it to the store.</summary>
public sealed class AttachmentService(
    IAttachmentStore store,
    IOptionsMonitor<OrderOpsOptions> options,
    TimeProvider clock,
    OrderOpsMetrics metrics,
    ILogger<AttachmentService> logger)
{
    /// <summary>Upper bound for the HTTP request that carries an upload; the file itself is limited by <see cref="OrderOpsOptions.MaxUploadBytes"/>.</summary>
    public const int RequestLimitBytes = 8 * 1024 * 1024;

    private const int SignatureBytes = 16;

    public Task<IReadOnlyList<AttachmentInfo>> ListAsync(CancellationToken cancellationToken = default) => store.ListAsync(cancellationToken);

    public Task<AttachmentContent?> OpenAsync(string name, CancellationToken cancellationToken = default) =>
        AttachmentRules.IsSafeName(name) ? store.OpenAsync(name, cancellationToken) : Task.FromResult<AttachmentContent?>(null);

    public async Task<ServiceResult<AttachmentInfo>> UploadAsync(string? fileName, Stream content, string? uploadedBy, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);

        var original = Path.GetFileName(fileName ?? string.Empty).Trim();
        if (original.Length == 0)
        {
            return ServiceResult<AttachmentInfo>.Failure("file", "Choose a file to upload.");
        }

        if (!AttachmentRules.TryGetContentType(original, out var contentType))
        {
            return ServiceResult<AttachmentInfo>.Failure("file", $"Only {AttachmentRules.AllowedExtensionsText} files can be uploaded.");
        }

        var limit = options.CurrentValue.MaxUploadBytes;
        var buffer = new MemoryStream();
        if (!await CopyWithinLimitAsync(content, buffer, limit, cancellationToken))
        {
            return ServiceResult<AttachmentInfo>.Failure("file", $"The file is larger than {FormatLimit(limit)}.");
        }

        if (buffer.Length == 0)
        {
            return ServiceResult<AttachmentInfo>.Failure("file", "The file is empty.");
        }

        var head = buffer.GetBuffer().AsSpan(0, (int)Math.Min(buffer.Length, SignatureBytes));
        if (!AttachmentRules.HasExpectedSignature(contentType, head))
        {
            return ServiceResult<AttachmentInfo>.Failure("file", $"The content of '{original}' does not look like a {Path.GetExtension(original).TrimStart('.').ToUpperInvariant()} file.");
        }

        buffer.Position = 0;
        var storedName = AttachmentRules.CreateStoredName(original, clock.GetUtcNow(), Guid.NewGuid());

        await using (buffer)
        {
            var info = await store.SaveAsync(new AttachmentUpload(storedName, original, contentType, buffer, uploadedBy), cancellationToken);
            metrics.AttachmentUploaded(contentType);
            logger.LogInformation("Attachment {attachment} uploaded ({length} bytes, {contentType}).", info.Name, info.Length, contentType);
            return ServiceResult<AttachmentInfo>.Success(info);
        }
    }

    private static async Task<bool> CopyWithinLimitAsync(Stream source, Stream destination, long limit, CancellationToken cancellationToken)
    {
        var chunk = new byte[81920];
        long total = 0;
        int read;

        while ((read = await source.ReadAsync(chunk, cancellationToken)) > 0)
        {
            total += read;
            if (total > limit)
            {
                return false;
            }

            await destination.WriteAsync(chunk.AsMemory(0, read), cancellationToken);
        }

        return true;
    }

    private static string FormatLimit(long bytes) =>
        bytes >= 1024 * 1024 ? $"{bytes / (1024d * 1024d):0.#} MiB" : $"{bytes / 1024d:0.#} KiB";
}
