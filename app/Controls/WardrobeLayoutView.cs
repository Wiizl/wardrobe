using Microsoft.Maui.Controls.Shapes;
using Wardrobe.Models;

namespace Wardrobe.Controls;

/// <summary>
/// Draws a wardrobe's shelf layout and raises <see cref="ShelfTapped"/> when a shelf is tapped.
/// Used for browsing (main page), choosing a shelf (item editor) and editing the layout (layout editor).
/// </summary>
public sealed class WardrobeLayoutView : ContentView
{
	/// <summary>Tall (narrow) layouts are capped at this height and centered instead of filling the width.</summary>
	const double MaxLayoutHeight = 460;

	const double Gap = 6;

	readonly ContentView _content = new();
	readonly Border _frame;
	readonly Dictionary<string, (Border View, Label Text, int Count)> _shelfViews = [];

	WardrobeDefinition? _wardrobe;
	IReadOnlyDictionary<string, int> _counts = new Dictionary<string, int>();
	string? _selectedShelfId;

	public event EventHandler<string>? ShelfTapped;

	public WardrobeLayoutView()
	{
		Content = _frame = new Border
		{
			HorizontalOptions = LayoutOptions.Center,
			StrokeThickness = 0,
			StrokeShape = new RoundRectangle { CornerRadius = 16 },
			Padding = 6,
			Content = _content,
		}.SetColor(BackgroundColorProperty, Theme.ShelfFrame);
	}

	public string? SelectedShelfId
	{
		get => _selectedShelfId;
		set
		{
			_selectedShelfId = value;
			foreach (var (id, shelf) in _shelfViews)
				ApplyStyle(shelf.View, shelf.Text, id == value);
		}
	}

	/// <summary>Shows <paramref name="wardrobe"/> with the item count (shelfId → count) on each shelf.</summary>
	public void SetWardrobe(WardrobeDefinition? wardrobe, IReadOnlyDictionary<string, int> counts)
	{
		_wardrobe = wardrobe;
		_counts = counts;
		Rebuild();
		UpdateSize(Width);
	}

	protected override void OnSizeAllocated(double width, double height)
	{
		base.OnSizeAllocated(width, height);
		UpdateSize(width);
	}

	void UpdateSize(double width)
	{
		if (_wardrobe is null || width <= 0 || _wardrobe.AspectRatio <= 0)
			return;

		var height = Math.Round(width / _wardrobe.AspectRatio);
		var frameWidth = width;
		if (height > MaxLayoutHeight)
		{
			height = MaxLayoutHeight;
			frameWidth = Math.Round(height * _wardrobe.AspectRatio);
		}

		if (Math.Abs(HeightRequest - height) > 1)
			HeightRequest = height;
		if (Math.Abs(_frame.WidthRequest - frameWidth) > 1)
			_frame.WidthRequest = frameWidth;
	}

	/// <summary>Layout editor mode: every shelf shows its number or name (with the item count below).</summary>
	public bool ShowShelfNames { get; set; }

	void Rebuild()
	{
		_shelfViews.Clear();
		_content.Content = _wardrobe is null ? null : CreateNodeView(_wardrobe.Root);
	}

	View CreateNodeView(LayoutNode node)
	{
		if (node.IsShelf)
			return CreateShelfView(node);

		var grid = new Grid { ColumnSpacing = Gap, RowSpacing = Gap };
		for (int i = 0; i < node.Children.Count; i++)
		{
			var child = node.Children[i];
			var size = new GridLength(Math.Max(0.05, child.Weight), GridUnitType.Star);
			var view = CreateNodeView(child);
			if (node.Direction == SplitDirection.SideBySide)
			{
				grid.ColumnDefinitions.Add(new ColumnDefinition(size));
				Grid.SetColumn(view, i);
			}
			else
			{
				grid.RowDefinitions.Add(new RowDefinition(size));
				Grid.SetRow(view, i);
			}
			grid.Children.Add(view);
		}
		return grid;
	}

	Border CreateShelfView(LayoutNode shelf)
	{
		_counts.TryGetValue(shelf.Id, out var count);
		var countText = count == 1 ? "1 item" : $"{count} items";
		var hasName = !string.IsNullOrWhiteSpace(shelf.Name);
		var title = _wardrobe!.ShelfName(shelf.Id);

		var text = new FormattedString();
		if (ShowShelfNames || hasName)
		{
			// "3" / "Shoes" on top, item count below
			text.Spans.Add(new Span { Text = title, FontFamily = Theme.FontSemibold, FontSize = hasName ? 13 : 16 });
			if (count > 0 || !ShowShelfNames)   // the editor leaves out "0 items" to keep small shelves readable
				text.Spans.Add(new Span { Text = "\n" + countText, FontFamily = Theme.FontRegular, FontSize = 11 });
		}
		else
		{
			text.Spans.Add(new Span { Text = count.ToString(), FontFamily = Theme.FontSemibold, FontSize = 16 });
			text.Spans.Add(new Span { Text = count == 1 ? " item" : " items", FontFamily = Theme.FontRegular, FontSize = 12 });
		}

		var label = new Label
		{
			FormattedText = text,
			HorizontalOptions = LayoutOptions.Center,
			VerticalOptions = LayoutOptions.Center,
			HorizontalTextAlignment = TextAlignment.Center,
			LineBreakMode = LineBreakMode.TailTruncation,
			MaxLines = 3,
		};
		var border = new Border
		{
			StrokeThickness = 0,
			StrokeShape = new RoundRectangle { CornerRadius = 11 },
			Padding = 2,
			MinimumHeightRequest = 24,
			MinimumWidthRequest = 24,
			Content = label,
		};
		_shelfViews[shelf.Id] = (border, label, count);
		ApplyStyle(border, label, shelf.Id == _selectedShelfId);
		border.OnTapped(() => ShelfTapped?.Invoke(this, shelf.Id));
		SemanticProperties.SetDescription(border, $"{_wardrobe.ShelfTitle(shelf.Id)}, {countText}");
		return border;
	}

	void ApplyStyle(Border border, Label label, bool selected)
	{
		var spans = label.FormattedText.Spans;
		int count = _shelfViews.Values.FirstOrDefault(v => v.View == border).Count;
		if (selected)
		{
			border.SetColor(BackgroundColorProperty, Theme.Accent);
			foreach (var span in spans)
				span.SetColor(Span.TextColorProperty, Theme.OnAccent);
		}
		else
		{
			border.SetColor(BackgroundColorProperty, Theme.Shelf);
			spans[0].SetColor(Span.TextColorProperty, count > 0 || ShowShelfNames ? Theme.TextPrimary : Theme.TextSecondary);
			for (int i = 1; i < spans.Count; i++)
				spans[i].SetColor(Span.TextColorProperty, Theme.TextSecondary);
		}
	}
}
