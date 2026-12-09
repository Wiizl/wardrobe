using System.Net;

namespace Wardrobe.Services;

/// <summary>
/// Debug-only test setup (same as the TodoLists app): the emulator app talks to the API running on this PC and
/// logs itself in, so sync works from the first start.
///
/// How to use:
///   1. Start the API (from the repo root):   dotnet run --project server/Wardrobe.Api --launch-profile http
///      (listens on http://localhost:5151, Swagger at http://localhost:5151/swagger)
///   2. Run the app in Debug on the emulator (10.0.2.2 is its name for this PC), or on a phone on USB after
///      running "adb reverse tcp:5151 tcp:5151" (then 127.0.0.1 on the phone is this PC).
///   3. On start the app logs in as the debug account below (and creates it the first time, using the invite code
///      from server/Wardrobe.Api/appsettings.Development.json). Every save is uploaded a few seconds later; the
///      files appear in server/Wardrobe.Api/App_Data/users/debug/.
///
/// Release builds never contain any of this: UseLocalApi and DebugAutoLogin are always false there.
/// To debug on a real phone against Cloud Run, set UseLocalApi to false.
/// </summary>
public sealed partial class CloudSync
{
#if DEBUG
	const bool UseLocalApi = true;
	const bool DebugAutoLogin = true;
#else
	const bool UseLocalApi = false;
	const bool DebugAutoLogin = false;
#endif

	// The emulator reaches this PC as 10.0.2.2. A phone on USB reaches it as 127.0.0.1 after
	// "adb reverse tcp:5151 tcp:5151" (run it once per connection).
	static string LocalApiUrl => DeviceInfo.Current.DeviceType == DeviceType.Virtual ? "http://10.0.2.2:5151" : "http://127.0.0.1:5151";

	// test account that only exists on the local development API
	const string DebugUser = "debug";
	const string DebugPassword = "debug-password";
	const string DebugInviteCode = "dev-invite";

	/// <summary>Logs in as the debug account (registering it if the local API does not know it yet)
	/// and lines the stored data version up with the server, so the next upload is accepted.</summary>
	async Task DebugLoginAsync()
	{
		try
		{
			var error = await LoginAsync(DebugUser, DebugPassword);
			if (error != null)
				error = await RegisterAsync(DebugUser, DebugPassword, DebugInviteCode);
			if (error != null)
			{
				System.Diagnostics.Debug.WriteLine($"[CloudSync] debug login failed: {error}");
				return;
			}

			// the local API's App_Data may have been wiped or edited in Swagger: take its current version
			using var res = await Send(HttpMethod.Get, "data");
			Version = res.StatusCode == HttpStatusCode.NotFound ? "0" : res.Headers.ETag?.Tag.Trim('"');
			System.Diagnostics.Debug.WriteLine($"[CloudSync] debug login as '{Username}' OK, server version {Version}");
		}
		catch (Exception e)
		{
			System.Diagnostics.Debug.WriteLine($"[CloudSync] local API not reachable at {LocalApiUrl}: {e.Message}");
		}
	}
}
