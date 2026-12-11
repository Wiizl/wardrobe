using Wardrobe.Services;

namespace Wardrobe;

public partial class App : Application
{
	public App(CloudSync sync)
	{
		InitializeComponent();
		_ = sync.InitializeAsync();   // loads the data, restores the login and uploads pending changes
	}

	protected override Window CreateWindow(IActivationState? activationState)
	{
		return new Window(new SplashPage());
	}

	/// <summary>Rebuilds every tab, e.g. after a backup replaced all data.</summary>
	public static void Reload()
	{
		var window = Current?.Windows.FirstOrDefault();
		if (window is not null)
			window.Page = new AppShell();
	}
}
