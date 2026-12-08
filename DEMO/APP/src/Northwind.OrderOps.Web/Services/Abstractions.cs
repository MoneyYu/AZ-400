using Northwind.OrderOps.Web.Domain;

namespace Northwind.OrderOps.Web.Services;

public interface ICatalogRepository
{
    Task<IReadOnlyList<CatalogItem>> ListAsync(CancellationToken cancellationToken = default);
}

public interface IOrderRepository
{
    Task<IReadOnlyList<Order>> ListAsync(CancellationToken cancellationToken = default);

    Task<Order?> FindAsync(string id, CancellationToken cancellationToken = default);

    /// <summary>Stores a new order. Returns <see langword="false"/> when an order with the same id already exists.</summary>
    Task<bool> TryAddAsync(Order order, CancellationToken cancellationToken = default);
}

/// <param name="Name">Stored (flat) file name; this is the id used in URLs.</param>
/// <param name="OriginalName">The name the user uploaded, when known.</param>
/// <param name="IsSample">True for the files that ship in <c>sample-data\attachments</c>.</param>
public sealed record AttachmentInfo(
    string Name,
    string ContentType,
    long Length,
    DateTimeOffset? LastModified,
    string? OriginalName,
    bool IsSample)
{
    public bool IsImage => ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase);

    public bool IsPdf => string.Equals(ContentType, "application/pdf", StringComparison.OrdinalIgnoreCase);
}

public sealed class AttachmentContent(Stream content, AttachmentInfo info) : IAsyncDisposable
{
    public Stream Content { get; } = content;

    public AttachmentInfo Info { get; } = info;

    public ValueTask DisposeAsync() => Content.DisposeAsync();
}

public sealed record AttachmentUpload(string StoredName, string OriginalName, string ContentType, Stream Content, string? UploadedBy);

public interface IAttachmentStore
{
    Task<IReadOnlyList<AttachmentInfo>> ListAsync(CancellationToken cancellationToken = default);

    Task<AttachmentContent?> OpenAsync(string name, CancellationToken cancellationToken = default);

    /// <summary>Stores an upload under <see cref="AttachmentUpload.StoredName"/>, which must not exist yet.</summary>
    Task<AttachmentInfo> SaveAsync(AttachmentUpload upload, CancellationToken cancellationToken = default);
}

/// <summary>Where the data lives and whether it can be reached; used by /health/ready and /api/info.</summary>
public interface IStorageProbe
{
    /// <summary><c>local</c> or <c>azure</c>.</summary>
    string Kind { get; }

    /// <summary>A safe description (folder or account name), never a key.</summary>
    string Description { get; }

    Task<StorageCheck> CheckAsync(CancellationToken cancellationToken = default);
}

public sealed record StorageCheck(bool IsHealthy, string Message);
