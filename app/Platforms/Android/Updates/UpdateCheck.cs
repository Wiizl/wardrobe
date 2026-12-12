using Android;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Runtime;
using AndroidX.Core.App;
using AndroidX.Core.Content;
using AndroidX.Work;
using Java.Util.Concurrent;
using Xamarin.Google.Android.Play.Core.AppUpdate;
using Xamarin.Google.Android.Play.Core.AppUpdate.Install.Model;

namespace Wardrobe.Updates;

/// <summary>Tells the user when Google Play has a newer version of the app. Everything goes through Play's
/// In-App Updates API on the phone itself: no server of ours is involved.
/// <list type="bullet">
/// <item>A background job (<see cref="UpdateCheckWorker"/>) asks Play about once an hour and posts a notification
/// that opens the app's Play Store page, once per new version.</item>
/// <item>When the app comes to the front it asks Play too, and shows Play's own update screen if there is an update.</item>
/// </list>
/// Play only answers for an install that came from Play (internal testing counts); a debug build sideloaded from
/// Visual Studio gets an error, which is ignored.</summary>
public static class UpdateCheck
{
    const string WorkName = "wardrobe.update_check";
    const string ChannelId = "app_updates";
    const int NotificationId = 7301;
    const int PermissionRequestCode = 7302;

    const string PrefsName = "update_check";
    const string NotifiedCodePref = "notified_version_code";
    const string PromptedCodePref = "prompted_version_code";
    const string PromptedAtPref = "prompted_at";
    const string AskedPermissionPref = "asked_notification_permission";

    /// <summary>How often the launch check may show Play's update screen again for a version the user already turned down.</summary>
    static readonly TimeSpan PromptAgainAfter = TimeSpan.FromHours(24);

    static ISharedPreferences Prefs(Context context) => context.GetSharedPreferences(PrefsName, FileCreationMode.Private)!;

    // ---------------------------------------------------------------- background job

    /// <summary>Schedules the periodic check. Safe to call on every start: the job is kept, not restarted.
    /// Android keeps it across reboots and app updates; only "Force stop" or clearing the app's data removes it,
    /// and the next app start puts it back.</summary>
    public static void Schedule(Context context)
    {
        try
        {
            var constraints = new Constraints.Builder()
                .SetRequiredNetworkType(NetworkType.Connected!)
                .Build();

            var builder = new PeriodicWorkRequest.Builder(
                Java.Lang.Class.FromType(typeof(UpdateCheckWorker)), 1, TimeUnit.Hours!);
            builder.SetConstraints(constraints);
            var request = builder.Build().JavaCast<PeriodicWorkRequest>()!;

            // Update: a changed interval or constraint in a later app version replaces the old one, without resetting the timer
            WorkManager.GetInstance(context).EnqueueUniquePeriodicWork(WorkName, ExistingPeriodicWorkPolicy.Update!, request);
        }
        catch (Exception ex)
        {
            Android.Util.Log.Warn("UpdateCheck", $"Could not schedule the update check: {ex.Message}");
        }
    }

    /// <summary>Called by the background job: asks Play and notifies about a version not notified before.</summary>
    internal static void CheckInBackground(Context context)
    {
        var info = GetInfo(context, TimeSpan.FromSeconds(30));
        if (info == null) return;

        if (info.UpdateAvailability() == UpdateAvailability.UpdateAvailable)
            NotifyIfNew(context, info.AvailableVersionCode());
        else if (info.UpdateAvailability() == UpdateAvailability.UpdateNotAvailable)
            CancelNotification(context);   // already up to date, e.g. updated from the Play Store app
    }

    /// <summary>Asks Play about this app. Blocks, so never call it on the main thread. Null when Play can't answer.</summary>
    static AppUpdateInfo? GetInfo(Context context, TimeSpan timeout)
    {
        try
        {
            var manager = AppUpdateManagerFactory.Create(context);
            var result = Android.Gms.Tasks.TasksClass.Await(manager.GetAppUpdateInfo(), (long)timeout.TotalMilliseconds, TimeUnit.Milliseconds!);
            return result?.JavaCast<AppUpdateInfo>();
        }
        catch (Exception ex)
        {
            // no Play Store, not installed from Play (debug builds), offline, signed out...
            Android.Util.Log.Info("UpdateCheck", $"Play update info not available: {ex.Message}");
            return null;
        }
    }

    static void NotifyIfNew(Context context, int versionCode)
    {
        var prefs = Prefs(context);
        if (prefs.GetInt(NotifiedCodePref, 0) >= versionCode) return;   // this version (or a newer one) was already announced

        // notifications off (or Android 13+ permission not granted): don't mark the version, so it is announced once they're allowed
        if (!NotificationManagerCompat.From(context).AreNotificationsEnabled()) return;
        if (Build.VERSION.SdkInt >= BuildVersionCodes.Tiramisu &&
            ContextCompat.CheckSelfPermission(context, Manifest.Permission.PostNotifications) != Permission.Granted) return;

        CreateChannel(context);

        var appName = context.ApplicationInfo?.LoadLabel(context.PackageManager!) ?? "The app";
        var notification = new NotificationCompat.Builder(context, ChannelId)
            .SetSmallIcon(Resource.Drawable.update_notification_icon)
            .SetContentTitle("Update available")
            .SetContentText($"A new version of {appName} is ready in Google Play. Tap to update.")
            .SetContentIntent(PlayStorePageIntent(context))
            .SetAutoCancel(true)
            .SetPriority(NotificationCompat.PriorityDefault)
            .Build();

        NotificationManagerCompat.From(context).Notify(NotificationId, notification);
        prefs.Edit()!.PutInt(NotifiedCodePref, versionCode)!.Apply();
    }

    static void CancelNotification(Context context) => NotificationManagerCompat.From(context).Cancel(NotificationId);

    static void CreateChannel(Context context)
    {
        if (Build.VERSION.SdkInt < BuildVersionCodes.O) return;
        var channel = new NotificationChannel(ChannelId, "App updates", NotificationImportance.Default)
        {
            Description = "Tells you when a new version of the app is available in Google Play",
        };
        ((NotificationManager)context.GetSystemService(Context.NotificationService)!).CreateNotificationChannel(channel);
    }

    /// <summary>Opens this app's page in the Play Store app (the notification is only posted when Play itself said there is an update).</summary>
    static PendingIntent PlayStorePageIntent(Context context)
    {
        var intent = new Intent(Intent.ActionView, Android.Net.Uri.Parse("market://details?id=" + context.PackageName))
            .SetPackage("com.android.vending")
            .AddFlags(ActivityFlags.NewTask);
        return PendingIntent.GetActivity(context, NotificationId, intent, PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable)!;
    }

    // ---------------------------------------------------------------- when the app is opened

    /// <summary>Called from MainActivity.OnResume: if Play has an update, shows Play's full-screen update screen
    /// (at most once a day for the same version, so "No thanks" is respected), and resumes an update the user
    /// already accepted that was interrupted.</summary>
    public static void CheckOnResume(Activity activity)
    {
        var context = activity.ApplicationContext!;
        Task.Run(() =>
        {
            var info = GetInfo(context, TimeSpan.FromSeconds(15));
            if (info == null) return;

            var availability = info.UpdateAvailability();
            if (availability == UpdateAvailability.UpdateNotAvailable)
            {
                CancelNotification(context);
                return;
            }

            bool resume = availability == UpdateAvailability.DeveloperTriggeredUpdateInProgress;
            if (!resume && (availability != UpdateAvailability.UpdateAvailable || !ShouldPrompt(context, info.AvailableVersionCode()))) return;

            var options = AppUpdateOptions.DefaultOptions(AppUpdateType.Immediate);
            if (!info.IsUpdateTypeAllowed(options)) return;

            activity.RunOnUiThread(() =>
            {
                if (activity.IsFinishing || activity.IsDestroyed) return;
                try
                {
                    AppUpdateManagerFactory.Create(context).StartUpdateFlow(info, activity, options);
                    if (!resume) MarkPrompted(context, info.AvailableVersionCode());
                    CancelNotification(context);
                }
                catch (Exception ex)
                {
                    Android.Util.Log.Warn("UpdateCheck", $"Could not show the update screen: {ex.Message}");
                }
            });
        });
    }

    static bool ShouldPrompt(Context context, int versionCode)
    {
        var prefs = Prefs(context);
        if (prefs.GetInt(PromptedCodePref, 0) != versionCode) return true;
        var last = DateTimeOffset.FromUnixTimeMilliseconds(prefs.GetLong(PromptedAtPref, 0));
        return DateTimeOffset.UtcNow - last >= PromptAgainAfter;
    }

    static void MarkPrompted(Context context, int versionCode) =>
        Prefs(context).Edit()!
            .PutInt(PromptedCodePref, versionCode)!
            .PutLong(PromptedAtPref, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())!
            .Apply();

    // ---------------------------------------------------------------- notification permission (Android 13+)

    /// <summary>On Android 13+ apps must ask before posting notifications. Asks once, on the first start after
    /// this feature arrives; after that the user can turn it on in the app's Android settings.</summary>
    public static void RequestNotificationPermission(Activity activity)
    {
        if (Build.VERSION.SdkInt < BuildVersionCodes.Tiramisu) return;
        if (ContextCompat.CheckSelfPermission(activity, Manifest.Permission.PostNotifications) == Permission.Granted) return;

        var prefs = Prefs(activity);
        if (prefs.GetBoolean(AskedPermissionPref, false)) return;
        prefs.Edit()!.PutBoolean(AskedPermissionPref, true)!.Apply();

        ActivityCompat.RequestPermissions(activity, new[] { Manifest.Permission.PostNotifications }, PermissionRequestCode);
    }
}
