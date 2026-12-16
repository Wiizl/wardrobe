using Wardrobe.Controls;
using Wardrobe.Models;
using Wardrobe.Services;

namespace Wardrobe.Pages;

/// <summary>A saved item: its photo and notes. New ones arrive here straight after the photo is taken.</summary>
public partial class SavedItemPage : ContentPage
{
	readonly WardrobeStore _store;
	readonly SavedItem _item;
	readonly bool _isNew;
	string? _pendingImagePath;
	bool _busy, _done;

	/// <param name="existing">The item to show, or null for a new one.</param>
	/// <param name="pendingImagePath">A freshly taken (resized) photo, required for a new item.</param>
	public SavedItemPage(WardrobeStore store, SavedItem? existing, string? pendingImagePath)
	{
		_store = store;
		_isNew = existing is null;
		_item = existing?.Clone() ?? new SavedItem();
		_pendingImagePath = pendingImagePath;

		InitializeComponent();

		Header.Title = _isNew ? "Save for later" : "Saved item";
		Header.Subtitle = _isNew ? "" : _item.SavedText;
		Header.ActionText = _isNew ? "" : "Delete";
		NotesEditor.Text = _item.Notes;
		ShowPhoto();
	}

	protected override void OnAppearing()
	{
		base.OnAppearing();
		if (_isNew && string.IsNullOrEmpty(NotesEditor.Text))
			Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(300), () => NotesEditor.Focus());
	}

	bool HasChanges =>
		!_done && (_isNew || _pendingImagePath is not null || (NotesEditor.Text?.Trim() ?? "") != _item.Notes);

	void ShowPhoto()
	{
		var path = _pendingImagePath ?? _item.ImagePath;
		PhotoImage.Source = path is not null && File.Exists(path) ? ImageSource.FromFile(path) : null;
	}

	void OnNotesFocusChanged(object? sender, FocusEventArgs e) => ViewHelpers.OutlineParentOnFocus(sender, e);

	async void OnRetakeClicked(object? sender, EventArgs e)
	{
		if (_busy)
			return;
		NotesEditor.Unfocus();
		var photo = await PhotoCapture.TakePhotoAsync(Sheet);
		if (photo is null)
			return;

		SetBusy(true);
		try
		{
			await using var stream = await photo.OpenReadAsync();
			var path = await _store.ImportPendingImageAsync(stream);
			DeletePending();
			_pendingImagePath = path;
			ShowPhoto();
		}
		catch (Exception ex)
		{
			await Sheet.ShowMessageAsync("Couldn't use photo", ex.Message);
		}
		finally
		{
			SetBusy(false);
		}
	}

	async void OnSaveClicked(object? sender, EventArgs e)
	{
		if (_busy)
			return;
		NotesEditor.Unfocus();
		_item.Notes = NotesEditor.Text?.Trim() ?? "";

		SetBusy(true);
		try
		{
			await _store.SaveSavedItemAsync(_item, _pendingImagePath);
			_pendingImagePath = null;   // now owned by the store
			_done = true;
			await Navigation.PopAsync();
		}
		catch (Exception ex)
		{
			await Sheet.ShowMessageAsync("Couldn't save", ex.Message);
		}
		finally
		{
			SetBusy(false);
		}
	}

	async void OnDeleteClicked(object? sender, EventArgs e)
	{
		if (_busy || _isNew)
			return;
		NotesEditor.Unfocus();
		if (!await Sheet.ShowConfirmAsync("Delete saved item?", "Its photo and notes will be removed.", "Delete", destructive: true))
			return;

		SetBusy(true);
		try
		{
			await _store.DeleteSavedItemAsync(_item.Id);
			_done = true;
			await Navigation.PopAsync();
		}
		finally
		{
			SetBusy(false);
		}
	}

	async void OnBackTapped(object? sender, EventArgs e)
	{
		if (await ConfirmLeaveAsync())
			await Navigation.PopAsync();
	}

	protected override bool OnBackButtonPressed()
	{
		if (Sheet.HandleBack())
			return true;
		if (!HasChanges)
			return base.OnBackButtonPressed();
		Dispatcher.Dispatch(async () =>
		{
			if (await ConfirmLeaveAsync())
				await Navigation.PopAsync();
		});
		return true;
	}

	async Task<bool> ConfirmLeaveAsync()
	{
		if (!HasChanges)
			return true;
		NotesEditor.Unfocus();
		var leave = await Sheet.ShowConfirmAsync(
			_isNew ? "Discard this photo?" : "Discard changes?",
			_isNew ? "It hasn't been saved yet." : "Your changes haven't been saved.",
			"Discard", destructive: true);
		if (leave)
			_done = true;
		return leave;
	}

	protected override void OnNavigatedFrom(NavigatedFromEventArgs args)
	{
		base.OnNavigatedFrom(args);
		// Leaving without saving: drop the unsaved resized photo.
		if (!Navigation.NavigationStack.Contains(this))
			DeletePending();
	}

	void DeletePending()
	{
		if (_pendingImagePath is null)
			return;
		try { File.Delete(_pendingImagePath); } catch (IOException) { }
		_pendingImagePath = null;
	}

	void SetBusy(bool busy)
	{
		_busy = busy;
		Busy.IsVisible = busy;
	}
}
