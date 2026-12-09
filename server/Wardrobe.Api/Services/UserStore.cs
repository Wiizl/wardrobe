using System.Text.Json;

namespace Wardrobe.Api.Services;

public class UserRecord
{
    public string Username { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    /// <summary>Changes on every password change; tokens issued before that stop working.</summary>
    public string SecurityStamp { get; set; } = Guid.NewGuid().ToString("N");
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>All accounts live in a single "users.json" blob (fine for a handful of users).</summary>
public class UserStore(IBlobStore blobs)
{
    const string Key = "users.json";
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    readonly SemaphoreSlim _lock = new(1, 1);
    List<UserRecord>? _cache;

    /// <summary>Usernames are case-insensitive and stored lower-case.</summary>
    public static string Normalize(string username) => username.Trim().ToLowerInvariant();

    async Task<(List<UserRecord> users, string version)> ReadAsync(CancellationToken ct)
    {
        var blob = await blobs.GetAsync(Key, ct);
        if (blob == null) return ([], "0");
        return (JsonSerializer.Deserialize<List<UserRecord>>(blob.Content, Json) ?? [], blob.Version);
    }

    public async Task<UserRecord?> FindAsync(string username, CancellationToken ct = default)
    {
        var name = Normalize(username);
        var users = _cache ??= (await ReadAsync(ct)).users;
        return users.FirstOrDefault(u => u.Username == name);
    }

    /// <summary>Runs <paramref name="change"/> on a fresh copy of the list and saves it.
    /// Returns false (without saving) when the change returns false.</summary>
    public async Task<bool> UpdateAsync(Func<List<UserRecord>, bool> change, CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try
        {
            for (var attempt = 0; attempt < 3; attempt++)
            {
                var (users, version) = await ReadAsync(ct);
                if (!change(users)) return false;
                var bytes = JsonSerializer.SerializeToUtf8Bytes(users, Json);
                if (await blobs.PutAsync(Key, bytes, "application/json", version, ct) != null)
                {
                    _cache = users;
                    return true;
                }
            }
            throw new InvalidOperationException("users.json kept changing while saving, try again.");
        }
        finally { _lock.Release(); }
    }
}
