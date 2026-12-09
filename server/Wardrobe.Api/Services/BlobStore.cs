using System.Net;
using Google;
using Google.Cloud.Storage.V1;

namespace Wardrobe.Api.Services;

/// <summary>One stored file plus its version (used for optimistic concurrency).</summary>
public record Blob(byte[] Content, string Version, string ContentType);

/// <summary>Minimal key/value file storage. Keys look like "users/{user}/data.json".</summary>
public interface IBlobStore
{
    Task<Blob?> GetAsync(string key, CancellationToken ct = default);

    /// <summary>Writes the blob and returns its new version. When <paramref name="expectedVersion"/> is given
    /// and does not match the stored version ("0" = must not exist yet), nothing is written and null is returned.</summary>
    Task<string?> PutAsync(string key, byte[] content, string contentType, string? expectedVersion = null, CancellationToken ct = default);

    Task<IReadOnlyList<string>> ListAsync(string prefix, CancellationToken ct = default);
    Task DeleteAsync(string key, CancellationToken ct = default);
}

/// <summary>Google Cloud Storage bucket. The object generation is the version.</summary>
public class GcsBlobStore(StorageClient client, string bucket) : IBlobStore
{
    public async Task<Blob?> GetAsync(string key, CancellationToken ct = default)
    {
        try
        {
            var obj = await client.GetObjectAsync(bucket, key, cancellationToken: ct);
            using var ms = new MemoryStream();
            await client.DownloadObjectAsync(obj, ms, new DownloadObjectOptions { Generation = obj.Generation }, ct);
            return new Blob(ms.ToArray(), obj.Generation?.ToString() ?? "0", obj.ContentType ?? "application/octet-stream");
        }
        catch (GoogleApiException e) when (e.HttpStatusCode == HttpStatusCode.NotFound) { return null; }
    }

    public async Task<string?> PutAsync(string key, byte[] content, string contentType, string? expectedVersion = null, CancellationToken ct = default)
    {
        var options = new UploadObjectOptions();
        if (expectedVersion != null && long.TryParse(expectedVersion, out var gen))
            options.IfGenerationMatch = gen;   // 0 = "must not exist yet"
        try
        {
            using var ms = new MemoryStream(content);
            var obj = await client.UploadObjectAsync(bucket, key, contentType, ms, options, ct);
            return obj.Generation?.ToString();
        }
        catch (GoogleApiException e) when (e.HttpStatusCode == HttpStatusCode.PreconditionFailed) { return null; }
    }

    public async Task<IReadOnlyList<string>> ListAsync(string prefix, CancellationToken ct = default)
    {
        var names = new List<string>();
        await foreach (var o in client.ListObjectsAsync(bucket, prefix).WithCancellation(ct))
            names.Add(o.Name);
        return names;
    }

    public async Task DeleteAsync(string key, CancellationToken ct = default)
    {
        try { await client.DeleteObjectAsync(bucket, key, cancellationToken: ct); }
        catch (GoogleApiException e) when (e.HttpStatusCode == HttpStatusCode.NotFound) { }
    }
}

/// <summary>Plain folder on disk, for running the API locally without Google Cloud.</summary>
public class LocalBlobStore(string root) : IBlobStore
{
    static readonly SemaphoreSlim Lock = new(1, 1);

    string PathOf(string key) => Path.Combine(root, key.Replace('/', Path.DirectorySeparatorChar));
    static string VersionOf(string path) => File.GetLastWriteTimeUtc(path).Ticks.ToString();

    public async Task<Blob?> GetAsync(string key, CancellationToken ct = default)
    {
        var path = PathOf(key);
        if (!File.Exists(path)) return null;
        var type = path.EndsWith(".json") ? "application/json" : path.EndsWith(".jpg") ? "image/jpeg" : path.EndsWith(".png") ? "image/png" : "application/octet-stream";
        return new Blob(await File.ReadAllBytesAsync(path, ct), VersionOf(path), type);
    }

    public async Task<string?> PutAsync(string key, byte[] content, string contentType, string? expectedVersion = null, CancellationToken ct = default)
    {
        var path = PathOf(key);
        await Lock.WaitAsync(ct);
        try
        {
            var current = File.Exists(path) ? VersionOf(path) : "0";
            if (expectedVersion != null && expectedVersion != current) return null;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllBytesAsync(path, content, ct);
            if (VersionOf(path) == current)   // make sure the version always moves on
                File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddTicks(1));
            return VersionOf(path);
        }
        finally { Lock.Release(); }
    }

    public Task<IReadOnlyList<string>> ListAsync(string prefix, CancellationToken ct = default)
    {
        IReadOnlyList<string> result = !Directory.Exists(root) ? [] :
            Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
                .Select(f => Path.GetRelativePath(root, f).Replace(Path.DirectorySeparatorChar, '/'))
                .Where(k => k.StartsWith(prefix, StringComparison.Ordinal))
                .ToList();
        return Task.FromResult(result);
    }

    public Task DeleteAsync(string key, CancellationToken ct = default)
    {
        var path = PathOf(key);
        if (File.Exists(path)) File.Delete(path);
        return Task.CompletedTask;
    }
}
