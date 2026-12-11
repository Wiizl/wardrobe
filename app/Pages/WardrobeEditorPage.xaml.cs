using System.Text.Json;
using Wardrobe.Controls;
using Wardrobe.Models;
using Wardrobe.Services;

namespace Wardrobe.Pages;

/// <summary>
/// Create or edit a wardrobe: name, shape and the shelf layout. The layout is edited by tapping a shelf and
/// dividing, resizing, naming or removing it. Nothing is saved until "Save wardrobe".
/// </summary>
public partial class WardrobeEditorPage : ContentPage
{
	/// <summary>Shape presets (width / height). The first matching one is shown as selected.</summary>
	static readonly (string Key, string Text, double Ratio)[] Shapes =
	[
		("wide", "Wide", 1.6),
		("square", "Square", 1.0),
		("tall", "Tall", 0.75),
		("narrow", "Narrow", 0.5),
	];

	const double ResizeFactor = 1.25;   // one tap on Wider/Taller = 25 % bigger
	const double MinShare = 0.08;       // a part never gets smaller than 8 % of its row/column

	readonly WardrobeStore _store;
	readonly WardrobeDefinition _wardrobe;     // working copy
	readonly bool _isNew;
	readonly string _originalJson;
	readonly Dictionary<string, int> _storedCounts;
	readonly Stack<(LayoutNode Root, Dictionary<string, string> Moved, string? Selected)> _undo = new();

	/// <summary>Removed shelf id → shelf that took its place (their clothes move there on save).</summary>
	Dictionary<string, string> _moved = [];
	string? _selectedId;
	bool _saved;

	public WardrobeEditorPage(WardrobeStore store, WardrobeDefinition? existing)
	{
		_store = store;
		_isNew = existing is null;
		_wardrobe = existing?.Clone() ?? DefaultWardrobes.NewWardrobe(NextName(store));
		_originalJson = Snapshot();
		_storedCounts = store.GetShelfCounts(_wardrobe.Id);

		InitializeComponent();

		Header.Title = _isNew ? "New wardrobe" : "Edit wardrobe";
		Header.ActionText = _isNew ? "" : "Delete";
		NameEntry.Text = _wardrobe.Name;

		ShapeChips.SetItems(Shapes.Select(s => (s.Key, s.Text)), ClosestShape(_wardrobe.AspectRatio));

		Refresh();
	}

	static string NextName(WardrobeStore store)
	{
		var names = store.Wardrobes.Select(w => w.Name).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
		if (!names.Contains("Wardrobe"))
			return "Wardrobe";
		for (int i = 2; ; i++)
			if (!names.Contains($"Wardrobe {i}"))
				return $"Wardrobe {i}";
	}

	static string ClosestShape(double ratio) =>
		Shapes.MinBy(s => Math.Abs(Math.Log(s.Ratio / ratio))).Key;

	string Snapshot() => JsonSerializer.Serialize(_wardrobe, WardrobeJsonContext.Default.WardrobeDefinition);

	bool HasChanges => !_saved && Snapshot() != _originalJson;

	// ---------------- drawing ----------------

	void Refresh()
	{
		var counts = CurrentCounts();
		LayoutView.SetWardrobe(_wardrobe, counts);

		var shelf = _wardrobe.FindShelf(_selectedId);
		if (shelf is null)
			_selectedId = null;
		LayoutView.SelectedShelfId = _selectedId;

		int shelfCount = _wardrobe.Shelves.Count;
		HintLabel.Text = shelf is null
			? $"{shelfCount} {(shelfCount == 1 ? "shelf" : "shelves")} · tap a shelf to divide, resize, name or remove it"
			: "Tap another shelf to change it, or tap this one again to finish";
		UndoButton.IsEnabled = _undo.Count > 0;

		var wasVisible = ShelfPanel.IsVisible;
		ShelfPanel.IsVisible = shelf is not null;
		if (shelf is null)
			return;

		ShelfTitle.Text = _wardrobe.ShelfTitle(shelf.Id);
		counts.TryGetValue(shelf.Id, out var count);
		ShelfCount.Text = count == 1 ? "1 item" : $"{count} items";
		WidthRow.IsVisible = ResizeTarget(shelf, SplitDirection.SideBySide) is not null;
		HeightRow.IsVisible = ResizeTarget(shelf, SplitDirection.Stacked) is not null;
		RemoveButton.IsVisible = shelfCount > 1;

		if (ShelfNameEntry.Text != shelf.Name)
			ShelfNameEntry.Text = shelf.Name;
		ShelfNameEntry.Placeholder = $"e.g. Shoes (now: {_wardrobe.ShelfName(shelf.Id)})";

		if (!wasVisible)   // wait for the panel to be laid out, then bring it into view
			Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(120),
				() => _ = Scroller.ScrollToAsync(ShelfPanel, ScrollToPosition.End, true));
	}

	/// <summary>Item counts per shelf, including clothes that will move from removed shelves.</summary>
	Dictionary<string, int> CurrentCounts()
	{
		var result = new Dictionary<string, int>();
		foreach (var (shelfId, count) in _storedCounts)
		{
			var id = Resolve(shelfId);
			result[id] = result.GetValueOrDefault(id) + count;
		}
		return result;
	}

	string Resolve(string shelfId)
	{
		for (int guard = 0; guard < 100 && _moved.TryGetValue(shelfId, out var next); guard++)
			shelfId = next;
		return shelfId;
	}

	// ---------------- layout operations ----------------

	void SaveUndo() => _undo.Push((_wardrobe.Root.Clone(), new Dictionary<string, string>(_moved), _selectedId));

	void OnUndoClicked(object? sender, EventArgs e)
	{
		if (_undo.Count == 0)
			return;
		var (root, moved, selected) = _undo.Pop();
		_wardrobe.Root = root;
		_moved = moved;
		_selectedId = selected;
		Refresh();
	}

	void OnShelfTapped(object? sender, string shelfId)
	{
		ShelfNameEntry.Unfocus();
		_selectedId = _selectedId == shelfId ? null : shelfId;
		Refresh();
	}

	void OnSplitSideBySideClicked(object? sender, EventArgs e) => Split(SplitDirection.SideBySide);
	void OnSplitStackedClicked(object? sender, EventArgs e) => Split(SplitDirection.Stacked);

	/// <summary>
	/// Divides the selected shelf in two. Its clothes stay on the first (left/top) half. If the shelf's row or column
	/// already runs in that direction the new shelf simply joins it, so tapping "Top and bottom" three times on a column
	/// of equal shelves gives more equal shelves instead of ever-smaller slices.
	/// </summary>
	void Split(SplitDirection direction)
	{
		if (_wardrobe.FindShelf(_selectedId) is not { } shelf)
			return;
		SaveUndo();

		var parent = _wardrobe.Root.ParentOf(shelf);
		if (parent is not null && parent.Direction == direction)
		{
			var siblings = parent.Children;
			bool allEqual = siblings.All(c => Math.Abs(c.Weight - siblings[0].Weight) < 0.001);
			var added = LayoutNode.NewShelf(shelf.Weight / 2);
			shelf.Weight /= 2;
			siblings.Insert(siblings.IndexOf(shelf) + 1, added);
			if (allEqual)
				foreach (var child in siblings)
					child.Weight = 1;
		}
		else
		{
			var group = LayoutNode.Split(direction);
			group.Weight = shelf.Weight;
			Replace(parent, shelf, group);
			shelf.Weight = 1;
			group.Children.Add(shelf);
			group.Children.Add(LayoutNode.NewShelf());
		}
		Refresh();
	}

	void OnWiderClicked(object? sender, EventArgs e) => Resize(SplitDirection.SideBySide, ResizeFactor);
	void OnNarrowerClicked(object? sender, EventArgs e) => Resize(SplitDirection.SideBySide, 1 / ResizeFactor);
	void OnTallerClicked(object? sender, EventArgs e) => Resize(SplitDirection.Stacked, ResizeFactor);
	void OnShorterClicked(object? sender, EventArgs e) => Resize(SplitDirection.Stacked, 1 / ResizeFactor);

	/// <summary>
	/// The part that gets wider/taller for the selected shelf: the shelf itself, or the column/row it sits in,
	/// whichever is the nearest one placed side by side (for width) or stacked (for height).
	/// </summary>
	(LayoutNode Node, LayoutNode Parent)? ResizeTarget(LayoutNode shelf, SplitDirection direction)
	{
		var node = shelf;
		var parent = _wardrobe.Root.ParentOf(node);
		while (parent is not null && parent.Direction != direction)
		{
			node = parent;
			parent = _wardrobe.Root.ParentOf(parent);
		}
		return parent is null ? null : (node, parent);
	}

	void Resize(SplitDirection direction, double factor)
	{
		if (_wardrobe.FindShelf(_selectedId) is not { } shelf || ResizeTarget(shelf, direction) is not var (node, parent))
			return;

		var children = parent.Children;
		double total = children.Sum(c => c.Weight);
		double share = node.Weight / total;
		double maxShare = 1 - MinShare * (children.Count - 1);
		double newShare = Math.Clamp(share * factor, MinShare, maxShare);
		if (Math.Abs(newShare - share) < 0.001)
			return;   // already as big / small as it can be

		SaveUndo();
		// the others give up (or get) the difference in proportion to their size
		double othersOld = 1 - share, othersNew = 1 - newShare;
		foreach (var child in children)
		{
			double childShare = child == node ? newShare : child.Weight / total * othersNew / othersOld;
			child.Weight = Math.Max(MinShare, childShare) * children.Count;
		}
		Refresh();
	}

	async void OnRemoveClicked(object? sender, EventArgs e)
	{
		if (_wardrobe.FindShelf(_selectedId) is not { } shelf)
			return;
		var parent = _wardrobe.Root.ParentOf(shelf);
		if (parent is null)
			return;   // the last shelf can't be removed

		var siblings = parent.Children;
		int index = siblings.IndexOf(shelf);
		var neighbour = index > 0 ? siblings[index - 1] : siblings[index + 1];
		// the shelf right next to the removed one gets its space and clothes
		var target = index > 0 ? neighbour.Leaves().Last() : neighbour.Leaves().First();

		CurrentCounts().TryGetValue(shelf.Id, out var count);
		if (count > 0 && !await Sheet.ShowConfirmAsync("Remove this shelf?",
				$"{(count == 1 ? "The item" : $"The {count} items")} on {_wardrobe.ShelfTitle(shelf.Id)} will move to " +
				$"{_wardrobe.ShelfTitle(target.Id)}.",
				"Remove", destructive: true))
			return;

		SaveUndo();
		neighbour.Weight += shelf.Weight;
		siblings.RemoveAt(index);
		_moved[shelf.Id] = target.Id;
		if (siblings.Count == 1)
			Collapse(parent);
		_selectedId = target.Id;
		Refresh();
	}

	/// <summary>A group with one part left is replaced by that part (and merged into its parent if they run the same way).</summary>
	void Collapse(LayoutNode group)
	{
		var only = group.Children[0];
		var grandParent = _wardrobe.Root.ParentOf(group);
		only.Weight = group.Weight;
		Replace(grandParent, group, only);

		if (grandParent is not null && !only.IsShelf && only.Direction == grandParent.Direction)
		{
			// e.g. a column inside a column: lift its shelves up one level, keeping their sizes
			double sum = only.Children.Sum(c => c.Weight);
			foreach (var child in only.Children)
				child.Weight = child.Weight / sum * only.Weight;
			int at = grandParent.Children.IndexOf(only);
			grandParent.Children.RemoveAt(at);
			grandParent.Children.InsertRange(at, only.Children);
		}
		else if (grandParent is null)
		{
			only.Weight = 1;
		}
	}

	void Replace(LayoutNode? parent, LayoutNode oldNode, LayoutNode newNode)
	{
		if (parent is null)
			_wardrobe.Root = newNode;
		else
			parent.Children[parent.Children.IndexOf(oldNode)] = newNode;
	}

	void OnShelfNameChanged(object? sender, TextChangedEventArgs e)
	{
		if (_wardrobe.FindShelf(_selectedId) is not { } shelf || shelf.Name == (e.NewTextValue ?? ""))
			return;
		shelf.Name = e.NewTextValue ?? "";
		LayoutView.SetWardrobe(_wardrobe, CurrentCounts());
		LayoutView.SelectedShelfId = _selectedId;
		ShelfTitle.Text = _wardrobe.ShelfTitle(shelf.Id);
	}

	// ---------------- name / shape ----------------

	void OnNameChanged(object? sender, TextChangedEventArgs e)
	{
		_wardrobe.Name = e.NewTextValue?.Trim() ?? "";
		if (_wardrobe.Name.Length > 0)
		{
			NameBorder.MarkError(false);
			ErrorLabel.IsVisible = false;
		}
	}

	void OnShapeChanged(object? sender, string key)
	{
		_wardrobe.AspectRatio = Shapes.First(s => s.Key == key).Ratio;
		LayoutView.SetWardrobe(_wardrobe, CurrentCounts());
		LayoutView.SelectedShelfId = _selectedId;
	}

	void OnEntryFocusChanged(object? sender, FocusEventArgs e)
	{
		if (sender == NameEntry && ErrorLabel.IsVisible)
			return;   // keep the red outline until a name is typed
		ViewHelpers.OutlineParentOnFocus(sender, e);
	}

	// ---------------- save / delete / leave ----------------

	async void OnSaveClicked(object? sender, EventArgs e)
	{
		if (_wardrobe.Name.Length == 0)
		{
			NameEntry.Unfocus();
			NameBorder.MarkError(true);
			ErrorLabel.Text = "Please enter a name.";
			ErrorLabel.IsVisible = true;
			_ = Scroller.ScrollToAsync(0, 0, true);
			return;
		}

		SaveButton.IsEnabled = false;
		try
		{
			await _store.SaveWardrobeAsync(_wardrobe, _moved);
			_store.SelectedWardrobeId = _wardrobe.Id;
			_saved = true;
			await Navigation.PopAsync();
		}
		catch (Exception ex)
		{
			await Sheet.ShowMessageAsync("Couldn't save", ex.Message);
		}
		finally
		{
			SaveButton.IsEnabled = true;
		}
	}

	async void OnDeleteClicked(object? sender, EventArgs e)
	{
		if (_isNew)
			return;
		int count = _store.CountItems(_wardrobe.Id);
		var message = count == 0
			? "This wardrobe has no clothes in it."
			: $"{(count == 1 ? "The item" : $"All {count} items")} in it and {(count == 1 ? "its photo" : "their photos")} will be deleted too. This can't be undone.";
		if (!await Sheet.ShowConfirmAsync($"Delete {_wardrobe.Name}?", message, "Delete", destructive: true))
			return;

		await _store.DeleteWardrobeAsync(_wardrobe.Id);
		_saved = true;
		await Navigation.PopAsync();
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
		var leave = await Sheet.ShowConfirmAsync("Discard changes?",
			"Your changes to this wardrobe haven't been saved.", "Discard", destructive: true);
		if (leave)
			_saved = true;   // nothing more to ask
		return leave;
	}
}
