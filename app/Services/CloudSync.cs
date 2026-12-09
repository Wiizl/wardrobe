using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Serialization;

namespace Wardrobe.Services;

public enum SyncState { LoggedOut, Idle, Uploading, UpToDate, Offline, Conflict, Error }

/// <summary>
/// Backs the wardrobe data and clothing photos up to the Wardrobe API and restores them on a new phone
/// (same design as the TodoLists app). The password is never stored on the phone: only the token the server
/// hands out (in SecureStorage).
/// </summary>
public sealed partial class CloudSync
{
	/// <summary>Address of the deployed API (Cloud Run service URL), without a trailing slash.
	/// Debug builds use the API running on this PC instead, see CloudSync.Debug.cs.</summary>
	public static readonly string ApiUrl = UseLocalApi ? LocalApiUrl : "https://wardrobe-api-197793461634.europe-west1.run.app";

	const string TokenKey = "sync_token", UserKey = "sync_user";
	const string VersionPref = "sync_version", LastBackupPref = "sync_last_backup", DirtyPref = "sync_dirty", TokenDatePref = "sync_token_date";

	readonly WardrobeStore _store;
	readonly HttpClient _http = new() { BaseAddress = new Uri(ApiUrl + "/"), Timeout = TimeSpan.FromSeconds(30) };
	readonly SemaphoreSlim _uploadLock = new(1, 1);
	CancellationTokenSource? _debounce;
	string? _token;
	Task? _initTask;

	public CloudSync(WardrobeStore store)
	{
		_store = store;
		_store.Changed += ScheduleUpload;
	}

	public string? Username { get; private set; }
	public bool IsLoggedIn => _token != null;
	public SyncState State { get; private set; } = SyncState.LoggedOut;
	public string? LastError { get; private set; }

	/// <summary>Raised on the main thread whenever <see cref="State"/> changes.</summary>
	public event Action? StateChanged;

	public DateTime? LastBackup
		=> Preferences.Get(LastBackupPref, 0L) is var t and > 0 ? new DateTime(t, DateTimeKind.Utc).ToLocalTime() : null;

	static string? Version
	{
		get => Preferences.Get(VersionPref, (string?)null);
		set { if (value == null) Preferences.Remove(VersionPref); else Preferences.Set(VersionPref, value); }
	}

	void SetState(SyncState s, string? error = null)
	{
		State = s;
		LastError = error;
		MainThread.BeginInvokeOnMainThread(() => StateChanged?.Invoke());
	}

	// ---------------- start-up ----------------

	/// <summary>Reads the saved token, refreshes it when it is getting old and uploads changes that could not be
	/// sent last time. Safe to call more than once.</summary>
	public Task InitializeAsync() => _initTask ??= InitCoreAsync();

	async Task InitCoreAsync()
	{
		await _store.InitializeAsync();
		try
		{
			_token = await SecureStorage.Default.GetAsync(TokenKey);
			Username = await SecureStorage.Default.GetAsync(UserKey);
		}
		catch { _token = null; }   // keystore problems after a restore: just log in again

#if DEBUG
		if (UseLocalApi && DebugAutoLogin) await DebugLoginAsync();
#endif

		if (_token == null) { SetState(SyncState.LoggedOut); return; }
		SetState(SyncState.Idle);

		var issued = new DateTime(Preferences.Get(TokenDatePref, DateTime.UtcNow.Ticks), DateTimeKind.Utc);
		if (DateTime.UtcNow - issued > TimeSpan.FromDays(14))
		{
			try
			{
				using var res = await Send(HttpMethod.Post, "auth/refresh");
				if (res.IsSuccessStatusCode) await SaveTokenAsync((await res.Content.ReadFromJsonAsync(SyncJson.Default.TokenResponse))!);
				else if (res.StatusCode == HttpStatusCode.Unauthorized) { Expire(); return; }
			}
			catch { /* offline, try next time */ }
		}

		if (Preferences.Get(DirtyPref, false)) _ = UploadAsync();
	}

	// ---------------- account ----------------

	internal sealed record TokenResponse(string Username, string Token, DateTimeOffset ExpiresAt);
	internal sealed record ProblemResponse(string? Detail);
	internal sealed record LoginRequest(string Username, string Password);
	internal sealed record RegisterRequest(string Username, string Password, string InviteCode);
	internal sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

	/// <summary>Returns null on success, otherwise a message to show.</summary>
	public Task<string?> LoginAsync(string username, string password)
		=> AuthAsync("auth/login", JsonContent.Create(new LoginRequest(username, password), SyncJson.Default.LoginRequest));

	public Task<string?> RegisterAsync(string username, string password, string inviteCode)
		=> AuthAsync("auth/register", JsonContent.Create(new RegisterRequest(username, password, inviteCode), SyncJson.Default.RegisterRequest));

	public Task<string?> ChangePasswordAsync(string currentPassword, string newPassword)
		=> AuthAsync("auth/change-password", JsonContent.Create(new ChangePasswordRequest(currentPassword, newPassword), SyncJson.Default.ChangePasswordRequest));

	async Task<string?> AuthAsync(string path, HttpContent body)
	{
		try
		{
			using var res = await Send(HttpMethod.Post, path, body);
			if (!res.IsSuccessStatusCode) return await ErrorText(res);
			await SaveTokenAsync((await res.Content.ReadFromJsonAsync(SyncJson.Default.TokenResponse))!);
			SetState(SyncState.Idle);
			return null;
		}
		catch (Exception e) { return NetworkText(e); }
	}

	async Task SaveTokenAsync(TokenResponse t)
	{
		_token = t.Token;
		Username = t.Username;
		await SecureStorage.Default.SetAsync(TokenKey, t.Token);
		await SecureStorage.Default.SetAsync(UserKey, t.Username);
		Preferences.Set(TokenDatePref, DateTime.UtcNow.Ticks);
	}

	/// <summary>Forgets the account on this phone. The wardrobe data stays on the phone.</summary>
	public void Logout()
	{
		_debounce?.Cancel();
		_token = null;
		Username = null;
		SecureStorage.Default.Remove(TokenKey);
		SecureStorage.Default.Remove(UserKey);
		foreach (var p in new[] { VersionPref, LastBackupPref, DirtyPref, TokenDatePref }) Preferences.Remove(p);
		SetState(SyncState.LoggedOut);
	}

	void Expire()
	{
		Logout();
		SetState(SyncState.LoggedOut, "You were logged out (password changed on another phone?). Log in again.");
	}

	// ---------------- backup ----------------

	/// <summary>Called after every local save: uploads a few seconds later, so quick edits go up together.</summary>
	public void ScheduleUpload()
	{
		if (!IsLoggedIn) return;
		Preferences.Set(DirtyPref, true);
		_debounce?.Cancel();
		var cts = _debounce = new CancellationTokenSource();
		_ = Task.Delay(3000, cts.Token).ContinueWith(t => { if (!t.IsCanceled) _ = UploadAsync(); }, TaskScheduler.Default);
	}

	/// <summary>Uploads the data and the photos. <paramref name="overwrite"/> = replace the backup even if another phone changed it.</summary>
	public async Task UploadAsync(bool overwrite = false)
	{
		if (!IsLoggedIn) return;
		await _uploadLock.WaitAsync();
		try
		{
			SetState(SyncState.Uploading);
			Preferences.Set(DirtyPref, false);   // edits made while uploading set it again
			var (json, images) = await _store.SnapshotAsync();

			using var body = new StringContent(json, Encoding.UTF8, "application/json");
			var headers = new Dictionary<string, string>();
			if (!overwrite) headers["If-Match"] = $"\"{Version ?? "0"}\"";

			using var res = await Send(HttpMethod.Put, "data", body, headers);
			if (res.StatusCode == HttpStatusCode.PreconditionFailed)
			{
				Preferences.Set(DirtyPref, true);
				SetState(SyncState.Conflict, "The backup was changed from another phone.");
				return;
			}
			if (res.StatusCode == HttpStatusCode.Unauthorized) { Expire(); return; }
			if (!res.IsSuccessStatusCode) { Preferences.Set(DirtyPref, true); SetState(SyncState.Error, await ErrorText(res)); return; }
			Version = res.Headers.ETag?.Tag.Trim('"');

			await SyncImagesAsync(images);

			Preferences.Set(LastBackupPref, DateTime.UtcNow.Ticks);
			SetState(Preferences.Get(DirtyPref, false) ? SyncState.Idle : SyncState.UpToDate);
		}
		catch (Exception e)
		{
			Preferences.Set(DirtyPref, true);
			SetState(SyncState.Offline, NetworkText(e));
		}
		finally { _uploadLock.Release(); }
	}

	/// <summary>Photo files never change (a new photo gets a new name), so matching names is enough.</summary>
	async Task SyncImagesAsync(HashSet<string> wanted)
	{
		var onServer = (await ListServerImagesAsync()).ToHashSet();

		foreach (var name in wanted.Except(onServer))
		{
			var path = Path.Combine(WardrobeStore.ImagesDirectory, name);
			if (!File.Exists(path)) continue;
			using var body = new ByteArrayContent(await File.ReadAllBytesAsync(path));
			body.Headers.ContentType = new MediaTypeHeaderValue(name.EndsWith(".png") ? "image/png" : "image/jpeg");
			using var put = await Send(HttpMethod.Put, $"images/{Uri.EscapeDataString(name)}", body);
			put.EnsureSuccessStatusCode();
		}
		foreach (var name in onServer.Except(wanted))
			using (await Send(HttpMethod.Delete, $"images/{Uri.EscapeDataString(name)}")) { }
	}

	async Task<List<string>> ListServerImagesAsync()
	{
		using var list = await Send(HttpMethod.Get, "images");
		list.EnsureSuccessStatusCode();
		return (await list.Content.ReadFromJsonAsync(SyncJson.Default.ListString))!;
	}

	// ---------------- restore ----------------

	/// <summary>True/false = the server has / has no backup, null = could not reach it.</summary>
	public async Task<bool?> HasBackupAsync()
	{
		try
		{
			using var res = await Send(HttpMethod.Get, "data");
			if (res.StatusCode == HttpStatusCode.NotFound) return false;
			res.EnsureSuccessStatusCode();
			return true;
		}
		catch { return null; }
	}

	/// <summary>Replaces this phone's data with the backup. Returns null on success, otherwise a message.</summary>
	public async Task<string?> RestoreAsync()
	{
		await _uploadLock.WaitAsync();
		try
		{
			_debounce?.Cancel();
			using var res = await Send(HttpMethod.Get, "data");
			if (res.StatusCode == HttpStatusCode.NotFound) return "There is no backup on the server yet.";
			if (!res.IsSuccessStatusCode) return await ErrorText(res);
			var json = await res.Content.ReadAsStringAsync();
			var version = res.Headers.ETag?.Tag.Trim('"');

			// photos first, so items never point at pictures that are not there yet
			Directory.CreateDirectory(WardrobeStore.ImagesDirectory);
			foreach (var name in await ListServerImagesAsync())
			{
				var path = Path.Combine(WardrobeStore.ImagesDirectory, name);
				if (File.Exists(path)) continue;
				using var img = await Send(HttpMethod.Get, $"images/{Uri.EscapeDataString(name)}");
				if (img.IsSuccessStatusCode) await File.WriteAllBytesAsync(path, await img.Content.ReadAsByteArrayAsync());
			}

			await _store.ReplaceWithAsync(json);
			Version = version;
			Preferences.Set(DirtyPref, false);
			Preferences.Set(LastBackupPref, DateTime.UtcNow.Ticks);
			SetState(SyncState.UpToDate);
			return null;
		}
		catch (Exception e) { return NetworkText(e); }
		finally { _uploadLock.Release(); }
	}

	// ---------------- helpers ----------------

	async Task<HttpResponseMessage> Send(HttpMethod method, string path, HttpContent? content = null,
	                                     Dictionary<string, string>? headers = null)
	{
		var req = new HttpRequestMessage(method, path) { Content = content };
		if (_token != null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
		if (headers != null)
			foreach (var h in headers) req.Headers.TryAddWithoutValidation(h.Key, h.Value);
		return await _http.SendAsync(req);
	}

	static async Task<string> ErrorText(HttpResponseMessage res)
	{
		if (res.StatusCode == HttpStatusCode.TooManyRequests) return "Too many attempts. Wait a minute and try again.";
		try
		{
			var p = await res.Content.ReadFromJsonAsync(SyncJson.Default.ProblemResponse);
			if (!string.IsNullOrWhiteSpace(p?.Detail)) return p.Detail;
		}
		catch { }
		return $"Server error ({(int)res.StatusCode}).";
	}

	static string NetworkText(Exception e)
		=> e is HttpRequestException or TaskCanceledException ? $"Can't reach the server {ApiUrl}. Check your internet connection." : e.Message;
}

// Source-generated JSON for the API's request/response bodies (safe with trimming in Release builds).
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(CloudSync.TokenResponse))]
[JsonSerializable(typeof(CloudSync.ProblemResponse))]
[JsonSerializable(typeof(CloudSync.LoginRequest))]
[JsonSerializable(typeof(CloudSync.RegisterRequest))]
[JsonSerializable(typeof(CloudSync.ChangePasswordRequest))]
[JsonSerializable(typeof(List<string>))]
internal sealed partial class SyncJson : JsonSerializerContext
{
}
