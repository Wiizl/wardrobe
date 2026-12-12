using Wardrobe.Services;

namespace Wardrobe;

public partial class App : Application
{
	public App(CloudSync sync)
	{
		InitializeComponent();
		ColorSchemes.LoadResources(this);
		_ = sync.InitializeAsync();   // loads the data, restores the login and uploads pending changes
	}

	protected override Window CreateWindow(IActivationState? activationState)
	{
		return new Window(new SplashPage());
	}

	/// <summary>
	/// Rebuilds every tab, e.g. after a backup replaced all data or the color scheme changed.
	/// Applies the data's color scheme if it differs from the one on screen.
	/// </summary>
	public static void Reload(string? route = null)
	{
		var store = IPlatformApplication.Current?.Services.GetService<WardrobeStore>();
		if (Current is { } app && store is not null && store.Data.ColorScheme != ColorSchemes.Current)
			ColorSchemes.Switch(app, store.Data.ColorScheme);

		var window = Current?.Windows.FirstOrDefault();
		if (window is null)
			return;
		var shell = new AppShell();
		window.Page = shell;
		if (route is not null)
			_ = shell.GoToAsync($"//{route}", false);
	}
}
