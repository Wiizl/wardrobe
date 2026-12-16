using Microsoft.Extensions.Logging;
using Wardrobe.Pages;
using Wardrobe.Services;

namespace Wardrobe;

public static class MauiProgram
{
	public static MauiApp CreateMauiApp()
	{
		var builder = MauiApp.CreateBuilder();
		builder
			.UseMauiApp<App>()
			.ConfigureFonts(fonts =>
			{
				fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
				fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
			});

		// Entries and editors are drawn inside our own rounded field, so remove Android's underline.
		Microsoft.Maui.Handlers.EntryHandler.Mapper.AppendToMapping("Borderless", (handler, _) =>
		{
			handler.PlatformView.BackgroundTintList =
				Android.Content.Res.ColorStateList.ValueOf(Android.Graphics.Color.Transparent);
		});
		Microsoft.Maui.Handlers.EditorHandler.Mapper.AppendToMapping("Borderless", (handler, _) =>
		{
			handler.PlatformView.BackgroundTintList =
				Android.Content.Res.ColorStateList.ValueOf(Android.Graphics.Color.Transparent);
		});

		builder.Services.AddSingleton<IImageResizer, AndroidImageResizer>();
		builder.Services.AddSingleton<WardrobeStore>();
		builder.Services.AddSingleton<CloudSync>();
		builder.Services.AddTransient<MainPage>();
		builder.Services.AddTransient<SearchPage>();
		builder.Services.AddTransient<SavedPage>();
		builder.Services.AddTransient<AccountPage>();

#if DEBUG
		builder.Logging.AddDebug();
#endif

		return builder.Build();
	}
}
