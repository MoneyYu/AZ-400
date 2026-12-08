using System.Text.Json;
using Northwind.OrderOps.Web.Services;

namespace Northwind.OrderOps.Web.Infrastructure.Local;

/// <summary>Uploads live in <c>App_Data\uploads</c>; the files from <c>sample-data\attachments</c> are served read-only next to them.</summary>
public sealed class LocalAttachmentStore(SampleDataLocator sampleData, LocalDataPaths paths) : IAttachmentStore
{
    private const string SidecarSuffix = ".nwmeta.json";

    public async Task<IReadOnlyList<AttachmentInfo>> ListAsync(CancellationToken cancellationToken = default)
    {
        var result = new List<AttachmentInfo>();

        if (Directory.Exists(paths.Uploads))
        {
            foreach (var file in Directory.EnumerateFiles(paths.Uploads).Where(path => !path.EndsWith(SidecarSuffix, StringComparison.Ordinal)))
            {
                var info = await DescribeAsync(file, isSample: false, cancellationToken);
                if (info is not null)
                {
                    result.Add(info);
                }
            }
        }

        var uploaded = result.OrderByDescending(info => info.LastModified).ToList();

        var samples = sampleData.AttachmentsDirectory;
        if (samples is not null && Directory.Exists(samples))
        {
            foreach (var file in Directory.EnumerateFiles(samples).OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
            {
                var info = await DescribeAsync(file, isSample: true, cancellationToken);
                if (info is not null && uploaded.All(existing => existing.Name != info.Name))
                {
                    uploaded.Add(info);
                }
            }
        }

        return uploaded;
    }

    public async Task<AttachmentContent?> OpenAsync(string name, CancellationToken cancellationToken = default)
    {
        if (!AttachmentRules.IsSafeName(name))
        {
            return null;
        }

        foreach (var (directory, isSample) in Roots())
        {
            var path = Path.Combine(directory, name);
            if (!File.Exists(path))
            {
                continue;
            }

            var info = await DescribeAsync(path, isSample, cancellationToken);
            if (info is null)
            {
                return null;
            }

            var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, useAsync: true);
            return new AttachmentContent(stream, info);
        }

        return null;
    }

    public async Task<AttachmentInfo> SaveAsync(AttachmentUpload upload, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(paths.Uploads);
        var path = Path.Combine(paths.Uploads, upload.StoredName);

        await using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, useAsync: true))
        {
            await upload.Content.CopyToAsync(stream, cancellationToken);
        }

        var sidecar = new Sidecar(upload.OriginalName, upload.ContentType, upload.UploadedBy, DateTimeOffset.UtcNow);
        await File.WriteAllTextAsync(path + SidecarSuffix, JsonSerializer.Serialize(sidecar), cancellationToken);

        return (await DescribeAsync(path, isSample: false, cancellationToken))!;
    }

    private IEnumerable<(string Directory, bool IsSample)> Roots()
    {
        yield return (paths.Uploads, false);
        if (sampleData.AttachmentsDirectory is { } samples)
        {
            yield return (samples, true);
        }
    }

    private static async Task<AttachmentInfo?> DescribeAsync(string path, bool isSample, CancellationToken cancellationToken)
    {
        var name = Path.GetFileName(path);
        if (!AttachmentRules.IsSafeName(name))
        {
            return null;
        }

        var file = new FileInfo(path);
        string? original = null;
        string? contentType = null;

        var sidecarPath = path + SidecarSuffix;
        if (File.Exists(sidecarPath))
        {
            try
            {
                var sidecar = JsonSerializer.Deserialize<Sidecar>(await File.ReadAllTextAsync(sidecarPath, cancellationToken));
                original = sidecar?.OriginalName;
                contentType = sidecar?.ContentType;
            }
            catch (JsonException)
            {
                // A damaged sidecar only loses the original file name.
            }
        }

        if (contentType is null && !AttachmentRules.TryGetContentType(name, out contentType))
        {
            return null;
        }

        return new AttachmentInfo(name, contentType, file.Length, new DateTimeOffset(file.LastWriteTimeUtc, TimeSpan.Zero), original, isSample);
    }

    private sealed record Sidecar(string OriginalName, string ContentType, string? UploadedBy, DateTimeOffset UploadedUtc);
}

public sealed class LocalStorageProbe(LocalDataPaths paths, SampleDataLocator sampleData) : IStorageProbe
{
    public string Kind => "local";

    public string Description => paths.Root;

    public Task<StorageCheck> CheckAsync(CancellationToken cancellationToken = default)
    {
        if (!LocalDataPaths.IsWritable(paths.Root))
        {
            return Task.FromResult(new StorageCheck(false, $"The data folder {paths.Root} is not writable."));
        }

        var seed = sampleData.Directory is null ? "no seed data found" : "seed data found";
        return Task.FromResult(new StorageCheck(true, $"Local files in {paths.Root} ({seed})."));
    }
}
