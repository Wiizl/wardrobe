namespace Wardrobe;

/// <summary>
/// App color schemes. "System" is the palette in Colors.xaml (plain, follows the phone's light/dark mode); "Red" matches the splash screen
/// (near-black with a burgundy tint, crimson accent, cream text). The scheme is read once when the palette loads.
/// </summary>
public static class ColorSchemes
{
	public const string SystemTheme = "system";
	public const string Red = "red";

	const string PreferenceKey = "color_scheme";

	/// <summary>The scheme on screen. Cached in preferences so the right colors are there before the data file loads;
	/// the data file (backed up) is the source of truth, see App.Reload.</summary>
	public static string Current
	{
		get => Preferences.Default.Get(PreferenceKey, Red);
		private set => Preferences.Default.Set(PreferenceKey, value);
	}

	/// <summary>Builds the app resources: palette first, then the styles that read it.</summary>
	public static void LoadResources(Application app)
	{
		var resources = new ResourceDictionary();
		resources.MergedDictionaries.Add(new Palette());
		app.Resources = resources;
		resources.MergedDictionaries.Add(new AppStyles());   // its StaticResource lookups find the palette via app.Resources
	}

	/// <summary>Switches colors. Pages built afterwards use them, so call App.Reload to rebuild the tabs.</summary>
	public static void Switch(Application app, string scheme)
	{
		Current = scheme;
		LoadResources(app);
#if ANDROID
		(Platform.CurrentActivity as MainActivity)?.ApplySystemBars();
#endif
	}

	static readonly Dictionary<string, string> RedColors = new()
	{
		["BackgroundLight"] = "#FAF4F2",
		["BackgroundDark"] = "#0B0708",

		["SurfaceLight"] = "#FFFFFF",
		["SurfaceDark"] = "#1A1012",

		["SurfaceVariantLight"] = "#F4E8E6",
		["SurfaceVariantDark"] = "#28171B",

		["ShelfFrameLight"] = "#EBDAD7",
		["ShelfFrameDark"] = "#0B0708",

		["ShelfLight"] = "#FFFFFF",
		["ShelfDark"] = "#2F1B20",

		["OutlineLight"] = "#E9D6D3",
		["OutlineDark"] = "#40252B",

		["TextPrimaryLight"] = "#1E1113",
		["TextPrimaryDark"] = "#F4E4DF",

		["TextSecondaryLight"] = "#7C6367",
		["TextSecondaryDark"] = "#B59C9F",

		["AccentLight"] = "#A3122A",
		["AccentDark"] = "#E23A50",

		["AccentSoftLight"] = "#F8E0E3",
		["AccentSoftDark"] = "#3B151B",

		["OnAccentLight"] = "#FFFFFF",
		["OnAccentDark"] = "#FFF4F2",

		// errors must not look like the (red) accent: amber/orange instead
		["DangerLight"] = "#D9480F",
		["DangerDark"] = "#FFA24C",

		["ScrimLight"] = "#66000000",
		["ScrimDark"] = "#B3000000",
	};

	public static void ApplyTo(ResourceDictionary palette)
	{
		if (Current != Red)
			return;
		foreach (var (key, hex) in RedColors)
			palette[key] = Color.FromArgb(hex);
	}
}
