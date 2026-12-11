using Wardrobe.Models;

namespace Wardrobe.Services;

/// <summary>
/// Starting wardrobes. They are only created on the very first start (or when a wardrobe from an older
/// version of the app has no layout yet); after that the user edits, adds and deletes wardrobes freely.
/// </summary>
public static class DefaultWardrobes
{
	public static IEnumerable<WardrobeDefinition> Create()
	{
		yield return MainWardrobe();
		yield return NarrowWardrobe();
	}

	/// <summary>Layout for a new wardrobe the user adds: one column of 4 shelves.</summary>
	public static WardrobeDefinition NewWardrobe(string name) => new()
	{
		Name = name,
		AspectRatio = 0.75,
		Root = LayoutNode.Split(SplitDirection.Stacked,
			LayoutNode.NewShelf(), LayoutNode.NewShelf(), LayoutNode.NewShelf(), LayoutNode.NewShelf()),
	};

	/// <summary>Narrow wardrobe: 5 shelves stacked vertically.</summary>
	static WardrobeDefinition NarrowWardrobe() => new()
	{
		Id = "narrow",
		Name = "Narrow wardrobe",
		AspectRatio = 0.5,
		Root = LayoutNode.Split(SplitDirection.Stacked,
			Enumerable.Range(1, 5).Select(i => Shelf($"narrow-{i}")).ToArray()),
	};

	/// <summary>
	/// ┌──────────────┬────────────┐
	/// │      1       │     3      │
	/// ├──────────────┼─────┬──────┤
	/// │              │  4  │  5   │
	/// │              ├─────┼──────┤
	/// │      2       │  6  │  7   │
	/// │              ├─────┼──────┤
	/// │              │  8  │  9   │
	/// │              ├─────┼──────┤
	/// │              │ 10  │ 11   │
	/// └──────────────┴─────┴──────┘
	/// (shelf ids main-1 … main-11 as drawn)
	/// </summary>
	static WardrobeDefinition MainWardrobe()
	{
		static LayoutNode Row(int left, int right) =>
			LayoutNode.Split(SplitDirection.SideBySide, Shelf($"main-{left}"), Shelf($"main-{right}"));

		var leftColumn = LayoutNode.Split(SplitDirection.Stacked, Shelf("main-1"), Shelf("main-2", 4));
		leftColumn.Weight = 2;
		var rightColumn = LayoutNode.Split(SplitDirection.Stacked,
			Shelf("main-3"), Row(4, 5), Row(6, 7), Row(8, 9), Row(10, 11));
		rightColumn.Weight = 2;

		return new WardrobeDefinition
		{
			Id = "main",
			Name = "Main wardrobe",
			AspectRatio = 570.0 / 370.0,
			Root = LayoutNode.Split(SplitDirection.SideBySide, leftColumn, rightColumn),
		};
	}

	static LayoutNode Shelf(string id, double weight = 1) => new() { Id = id, Weight = weight };
}
