using Android.App;
using Android.Runtime;

namespace Wardrobe;

#if DEBUG
// debug builds talk to the local API over plain http (see Services/CloudSync.Debug.cs); release builds stay https-only
[Application(UsesCleartextTraffic = true)]
#else
[Application]
#endif
public class MainApplication : MauiApplication
{
	public MainApplication(IntPtr handle, JniHandleOwnership ownership)
		: base(handle, ownership)
	{
	}

	protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();

	public override void OnCreate()
	{
		base.OnCreate();
		Updates.UpdateCheck.Schedule(this);   // background check for a newer version in Google Play
	}
}
