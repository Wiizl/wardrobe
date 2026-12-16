using Wardrobe.Controls;
using Wardrobe.Models;
using Wardrobe.Services;

namespace Wardrobe.Pages;

/// <summary>Things you don't own but might buy later: photo + notes, newest first.</summary>
public partial class SavedPage : ContentPage
{
	readonly WardrobeStore _store;
	bool _busy;

	public SavedPage(WardrobeStore store)
	{
		_store = store;
		InitializeComponent();

		AddButtonContent.Children.Add(Icons.Create(Icons.Camera, Theme.OnAccent));
		AddButtonContent.Children.Add(new Label
		{
			Text = "Take photo",
			FontFamily = Theme.FontSemibold,
			FontSize = 16,
			VerticalOptions = LayoutOptions.Center,
		}.SetColor(Label.TextColorProperty, Theme.OnAccent));
		AddButton.OnTapped(OnAddTapped);
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();
		await _store.InitializeAsync();
		Refresh();   // items may have been added, edited or deleted since last time
	}

	protected override bool OnBackButtonPressed() => Sheet.HandleBack() || base.OnBackButtonPressed();

	void Refresh()
	{
		var items = _store.GetSavedItems();
		ListView.ItemsSource = items;
		Header.Subtitle = items.Count switch
		{
			0 => "Things you might buy later",
			1 => "1 thing you might buy later",
			_ => $"{items.Count} things you might buy later",
		};
	}

	async void OnAddTapped()
	{
		if (_busy)
			return;
		var photo = await PhotoCapture.TakePhotoAsync(Sheet);
		if (photo is null)
			return;

		string pendingPath;
		SetBusy(true);
		try
		{
			await using var stream = await photo.OpenReadAsync();
			pendingPath = await _store.ImportPendingImageAsync(stream);
		}
		catch (Exception ex)
		{
			SetBusy(false);
			await Sheet.ShowMessageAsync("Couldn't use photo", ex.Message);
			return;
		}
		SetBusy(false);
		await Navigation.PushAsync(new SavedItemPage(_store, null, pendingPath));
	}

	async void OnItemTapped(object? sender, TappedEventArgs e)
	{
		if ((sender as BindableObject)?.BindingContext is SavedItem item)
			await Navigation.PushAsync(new SavedItemPage(_store, item, null));
	}

	void SetBusy(bool busy)
	{
		_busy = busy;
		Busy.IsVisible = busy;
	}
}
