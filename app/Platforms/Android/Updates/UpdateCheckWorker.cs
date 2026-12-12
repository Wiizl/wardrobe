using Android.Content;
using Android.Runtime;
using AndroidX.Work;

namespace Wardrobe.Updates;

/// <summary>The periodic background job scheduled by <see cref="UpdateCheck.Schedule"/>. Android runs it
/// even when the app is closed, starting the app's process just for this.</summary>
// A fixed Java name: WorkManager stores the worker's class name in its database, and a generated name could
// change between builds, leaving the saved job pointing at a class that no longer exists.
[Register("com.wiizl.hanger.UpdateCheckWorker")]
public class UpdateCheckWorker : Worker
{
    public UpdateCheckWorker(Context context, WorkerParameters workerParams) : base(context, workerParams) { }

    public override Result DoWork()
    {
        try
        {
            UpdateCheck.CheckInBackground(ApplicationContext);
        }
        catch (Exception ex)
        {
            Android.Util.Log.Warn("UpdateCheck", $"Background update check failed: {ex.Message}");
        }
        // always success: a failed check simply waits for the next run in about an hour instead of retrying
        return Result.InvokeSuccess();
    }
}
