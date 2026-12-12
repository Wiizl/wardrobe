using Wardrobe.Controls;
using Wardrobe.Models;
using Wardrobe.Services;

namespace Wardrobe.Pages;

/// <summary>Add a new clothing item, or view/edit an existing one (incl. moving it to another shelf).</summary>
public partial class ItemEditPage : ContentPage
{
	readonly WardrobeStore _store;
	readonly ClothingItem _item;      // working copy
	readonly bool _isNew;
	string? _pendingImagePath;        // resized image not yet saved
	bool _busy;

	public ItemEditPage(WardrobeStore store, ClothingItem? existing, string wardrobeId, string? shelfId)
	{
		_store = store;
		_isNew = existing is null;
		_item = existing?.Clone() ?? new ClothingItem { WardrobeId = wardrobeId, ShelfId = shelfId ?? "" };

		InitializeComponent();

		Header.Title = _isNew ? "New item" : "Edit item";
		Header.ActionText = _isNew ? "" : "Delete";

		NameEntry.Text = _item.Name;

		TypeField.Text = _item.Type;

		ColorPicker.SelectedColor = _item.Color;
		UpdateColorName();

		AtBottomSwitch.IsToggled = _item.IsAtBottom;
		NotesEditor.Text = _item.Notes;

		WardrobeChips.SetItems(store.Wardrobes.Select(w => (w.Id, w.Name)), _item.WardrobeId);
		WardrobeChips.IsVisible = store.Wardrobes.Count > 1;

		ShowImage(_item.ImagePath);
		ShowWardrobe();
	}

	protected override bool OnBackButtonPressed() => Sheet.HandleBack() || base.OnBackButtonPressed();

	void ShowImage(string? path)
	{
		var has = !string.IsNullOrEmpty(path) && File.Exists(path);
		ItemImage.Source = has ? ImageSource.FromFile(path) : null;
		NoImage.IsVisible = !has;
	}

	void ShowWardrobe()
	{
		var wardrobe = _store.GetWardrobe(_item.WardrobeId);
		LayoutView.SetWardrobe(wardrobe, _store.GetShelfCounts(_item.WardrobeId));
		LayoutView.SelectedShelfId = _item.ShelfId;

		var shelf = wardrobe?.FindShelf(_item.ShelfId);
		ShelfLabel.Text = shelf is null
			? "Tap the shelf where this item goes"
			: $"{wardrobe!.ShelfTitle(shelf.Id)} · tap another shelf to move it";
	}

	async void OnTypeTapped(object? sender, EventArgs e)
	{
		var type = await Sheet.ShowChipGroupsAsync("Type", TypeGroups(), TypeField.Text);
		if (type is not null)
		{
			TypeField.Text = type;
			ClearError(Field.Type);
		}
	}

	/// <summary>The type picker's groups: the types used most so far first, then every type by category.</summary>
	List<(string, IReadOnlyList<string>)> TypeGroups()
	{
		var groups = new List<(string, IReadOnlyList<string>)>();

		var mostUsed = _store.Data.Items
			.Where(i => !string.IsNullOrWhiteSpace(i.Type))
			.GroupBy(i => i.Type)
			.OrderByDescending(g => g.Count())
			.ThenBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase)
			.Take(6)
			.Select(g => g.Key)
			.ToList();
		// a type that is no longer in the list (older data) stays choosable
		if (!string.IsNullOrWhiteSpace(_item.Type) && !ClothingTypes.All.Contains(_item.Type) && !mostUsed.Contains(_item.Type))
			mostUsed.Insert(0, _item.Type);
		if (mostUsed.Count > 0)
			groups.Add(("Most used", mostUsed));

		foreach (var (group, types) in ClothingTypes.Groups)
			groups.Add((group, types));
		return groups;
	}

	void OnColorChanged(object? sender, EventArgs e)
	{
		UpdateColorName();
		ClearError(Field.Color);
	}

	void OnNameChanged(object? sender, TextChangedEventArgs e)
	{
		if (!string.IsNullOrWhiteSpace(e.NewTextValue))
			ClearError(Field.Name);
	}

	void OnNotesFocusChanged(object? sender, FocusEventArgs e) => ViewHelpers.OutlineParentOnFocus(sender, e);

	void OnNameFocusChanged(object? sender, FocusEventArgs e)
	{
		if (_errors.Contains(Field.Name))
			return;   // keep the red outline until a name is typed
		ViewHelpers.OutlineParentOnFocus(sender, e);
	}

	void OnAtBottomRowTapped(object? sender, TappedEventArgs e) => AtBottomSwitch.Toggle();

	void UpdateColorName() =>
		ColorName.Text = ColorPicker.SelectedColor is { } c ? ClothingColors.DisplayName(c) : "None";

	void OnWardrobeChanged(object? sender, string wardrobeId)
	{
		if (wardrobeId == _item.WardrobeId)
			return;
		_item.WardrobeId = wardrobeId;
		_item.ShelfId = "";   // shelves belong to a specific wardrobe
		ShowWardrobe();
	}

	void OnShelfTapped(object? sender, string shelfId)
	{
		_item.ShelfId = shelfId;
		ShowWardrobe();
		ClearError(Field.Shelf);
	}

	async void OnPickPhotoClicked(object? sender, EventArgs e)
	{
		try
		{
			var results = await MediaPicker.Default.PickPhotosAsync(new MediaPickerOptions
			{
				Title = "Select a photo",
				SelectionLimit = 1,
			});
			await ImportAsync(results?.FirstOrDefault());
		}
		catch (Exception ex)
		{
			await Sheet.ShowMessageAsync("Couldn't pick photo", ex.Message);
		}
	}

	async void OnTakePhotoClicked(object? sender, EventArgs e)
	{
		try
		{
			if (!MediaPicker.Default.IsCaptureSupported)
			{
				await Sheet.ShowMessageAsync("No camera", "This device has no camera.");
				return;
			}
			if (await Permissions.RequestAsync<Permissions.Camera>() != PermissionStatus.Granted)
				return;

			await ImportAsync(await MediaPicker.Default.CapturePhotoAsync());
		}
		catch (Exception ex)
		{
			await Sheet.ShowMessageAsync("Couldn't take photo", ex.Message);
		}
	}

	async Task ImportAsync(FileResult? file)
	{
		if (file is null)
			return;

		SetBusy(true);
		try
		{
			await using var stream = await file.OpenReadAsync();
			var path = await _store.ImportPendingImageAsync(stream);
			DeletePending();
			_pendingImagePath = path;
			ShowImage(path);
			ClearError(Field.Photo);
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

		var name = NameEntry.Text?.Trim() ?? "";
		if (!Validate(name))
			return;

		_item.Name = name;
		_item.Color = ColorPicker.SelectedColor;
		_item.Type = TypeField.Text;
		_item.IsAtBottom = AtBottomSwitch.IsToggled;
		_item.Notes = NotesEditor.Text?.Trim() ?? "";

		SetBusy(true);
		try
		{
			await _store.SaveItemAsync(_item, _pendingImagePath);
			_pendingImagePath = null;
			ShowSavedLocationOnReturn();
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

	// ---------------- required fields ----------------

	enum Field { Photo, Name, Type, Color, Shelf }

	readonly HashSet<Field> _errors = [];

	/// <summary>
	/// Every field is required. Missing ones get a red outline and the first one is explained in red above
	/// the Save button (like the TodoLists app). Each outline goes away as soon as that field is filled in.
	/// </summary>
	bool Validate(string name)
	{
		_errors.Clear();
		bool hasImage = _pendingImagePath is not null || (_item.ImagePath is { } p && File.Exists(p));
		if (!hasImage) _errors.Add(Field.Photo);
		if (name.Length == 0) _errors.Add(Field.Name);
		if (string.IsNullOrWhiteSpace(TypeField.Text)) _errors.Add(Field.Type);
		if (ColorPicker.SelectedColor is null) _errors.Add(Field.Color);
		if (_store.GetWardrobe(_item.WardrobeId)?.FindShelf(_item.ShelfId) is null) _errors.Add(Field.Shelf);

		ShowErrors();
		if (_errors.Count == 0)
			return true;

		NameEntry.Unfocus();
		// scroll to the first problem so the red outline is visible
		View first = _errors.Min() switch
		{
			Field.Photo => PhotoBox,
			Field.Name => NameBorder,
			Field.Type => TypeField,
			Field.Color => ColorBox,
			_ => LayoutBox,
		};
		_ = Scroller.ScrollToAsync(first, ScrollToPosition.Center, true);
		return false;
	}

	void ClearError(Field field)
	{
		if (_errors.Remove(field))
			ShowErrors();
	}

	void ShowErrors()
	{
		PhotoBox.MarkError(_errors.Contains(Field.Photo));
		NameBorder.MarkError(_errors.Contains(Field.Name));
		TypeField.SetError(_errors.Contains(Field.Type));
		ColorBox.MarkError(_errors.Contains(Field.Color));
		LayoutBox.MarkError(_errors.Contains(Field.Shelf));

		ErrorLabel.IsVisible = _errors.Count > 0;
		ErrorLabel.Text = _errors.Count switch
		{
			0 => "",
			> 1 => "Please fill in the highlighted fields.",
			_ => _errors.First() switch
			{
				Field.Photo => "Please add a photo.",
				Field.Name => "Please enter a name.",
				Field.Type => "Please choose a type.",
				Field.Color => "Please choose a color.",
				_ => "Please tap the shelf where this item goes.",
			},
		};
	}

	/// <summary>
	/// If this page was opened from a shelf page and the item ended up on a different shelf,
	/// swap that shelf page for the one the item was saved on, so going back shows the item.
	/// </summary>
	void ShowSavedLocationOnReturn()
	{
		_store.SelectedWardrobeId = _item.WardrobeId;

		var stack = Navigation.NavigationStack;
		var index = stack.ToList().IndexOf(this);
		if (index < 1 || stack[index - 1] is not ShelfPage previous)
			return;
		if (previous.WardrobeId == _item.WardrobeId && previous.ShelfId == _item.ShelfId)
			return;

		Navigation.InsertPageBefore(new ShelfPage(_store, _item.WardrobeId, _item.ShelfId), this);
		Navigation.RemovePage(previous);
	}

	async void OnDeleteClicked(object? sender, EventArgs e)
	{
		if (_busy || _isNew)
			return;
		if (!await Sheet.ShowConfirmAsync("Delete item?", $"\"{_item.Name}\" and its photo will be removed.", "Delete", destructive: true))
			return;

		SetBusy(true);
		try
		{
			await _store.DeleteItemAsync(_item.Id);
			DeletePending();
			await Navigation.PopAsync();
		}
		finally
		{
			SetBusy(false);
		}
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
