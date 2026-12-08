using System.Reflection;
using Microsoft.Extensions.Options;

namespace Northwind.OrderOps.UnitTests.Support;

/// <summary>A clock the test moves by hand.</summary>
internal sealed class ManualClock(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _now = start;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}

internal sealed class StaticOptionsMonitor<T>(T value) : IOptionsMonitor<T>
{
    public T CurrentValue { get; set; } = value;

    public T Get(string? name) => CurrentValue;

    public IDisposable? OnChange(Action<T, string?> listener) => null;
}

internal sealed class InMemoryCatalogRepository(IEnumerable<CatalogItem> items) : ICatalogRepository
{
    public int Reads { get; private set; }

    public Task<IReadOnlyList<CatalogItem>> ListAsync(CancellationToken cancellationToken = default)
    {
        Reads++;
        return Task.FromResult<IReadOnlyList<CatalogItem>>(items.ToList());
    }
}

/// <summary>Like the Azure table: ids are matched exactly, so the case of an id matters.</summary>
internal sealed class InMemoryOrderRepository(IEnumerable<Order>? seed = null) : IOrderRepository
{
    private readonly List<Order> _orders = [.. seed ?? []];

    public IReadOnlyList<Order> Stored => _orders;

    /// <summary>Number of <see cref="TryAddAsync"/> calls that lose the race against another writer.</summary>
    public int Collisions { get; set; }

    public Task<IReadOnlyList<Order>> ListAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Order>>(_orders.OrderByDescending(order => order.OrderDate).ToList());

    public Task<Order?> FindAsync(string id, CancellationToken cancellationToken = default) =>
        Task.FromResult(_orders.FirstOrDefault(order => order.Id == id));

    public Task<bool> TryAddAsync(Order order, CancellationToken cancellationToken = default)
    {
        if (Collisions > 0)
        {
            // Somebody else got the number first.
            Collisions--;
            _orders.Add(order with { CustomerName = "Concurrent writer" });
            return Task.FromResult(false);
        }

        if (_orders.Any(existing => existing.Id == order.Id))
        {
            return Task.FromResult(false);
        }

        _orders.Add(order);
        return Task.FromResult(true);
    }
}

internal sealed class InMemoryAttachmentStore : IAttachmentStore
{
    private readonly Dictionary<string, (byte[] Bytes, AttachmentInfo Info)> _files = new(StringComparer.Ordinal);

    public IReadOnlyCollection<AttachmentInfo> Saved => [.. _files.Values.Select(file => file.Info)];

    public void AddSample(string name, byte[] bytes, string contentType = "application/pdf") =>
        _files[name] = (bytes, new AttachmentInfo(name, contentType, bytes.Length, null, null, IsSample: true));

    public Task<IReadOnlyList<AttachmentInfo>> ListAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<AttachmentInfo>>(_files.Values.Select(file => file.Info).ToList());

    public Task<AttachmentContent?> OpenAsync(string name, CancellationToken cancellationToken = default) =>
        Task.FromResult(_files.TryGetValue(name, out var file) ? new AttachmentContent(new MemoryStream(file.Bytes), file.Info) : null);

    public async Task<AttachmentInfo> SaveAsync(AttachmentUpload upload, CancellationToken cancellationToken = default)
    {
        using var buffer = new MemoryStream();
        await upload.Content.CopyToAsync(buffer, cancellationToken);

        var info = new AttachmentInfo(upload.StoredName, upload.ContentType, buffer.Length, DateTimeOffset.UnixEpoch, upload.OriginalName, IsSample: false);
        _files.Add(upload.StoredName, (buffer.ToArray(), info));
        return info;
    }
}

internal sealed class FakeSecretLookup : ISecretLookup
{
    public Func<SecretReference, SecretSnapshot> Handler { get; set; } = _ => throw new InvalidOperationException("No handler set.");

    public List<SecretReference> Calls { get; } = [];

    public Task<SecretSnapshot> GetAsync(SecretReference reference, CancellationToken cancellationToken = default)
    {
        Calls.Add(reference);
        return Task.FromResult(Handler(reference));
    }
}

/// <summary>An assembly that only knows the attributes <c>BuildInfo</c> reads, so each stamping case can be tested.</summary>
internal sealed class StampedAssembly : Assembly
{
    private readonly Attribute[] _attributes;

    public StampedAssembly(string? informationalVersion, string? pricingSource = null)
    {
        var attributes = new List<Attribute>();
        if (informationalVersion is not null)
        {
            attributes.Add(new AssemblyInformationalVersionAttribute(informationalVersion));
        }

        if (pricingSource is not null)
        {
            attributes.Add(new AssemblyMetadataAttribute("PricingSource", pricingSource));
        }

        _attributes = [.. attributes];
    }

    public override object[] GetCustomAttributes(bool inherit) => _attributes;

    public override object[] GetCustomAttributes(Type attributeType, bool inherit)
    {
        var matches = _attributes.Where(attributeType.IsInstanceOfType).ToArray();
        var typed = (object[])Array.CreateInstance(attributeType, matches.Length);
        matches.CopyTo(typed, 0);
        return typed;
    }

    public override bool IsDefined(Type attributeType, bool inherit) => _attributes.Any(attributeType.IsInstanceOfType);

    public override AssemblyName GetName() => new("Stamped") { Version = new Version(9, 8, 7, 0) };
}
