using System.Text.Json.Serialization;

namespace Wardrobe.Models;

/// <summary>
/// A wardrobe and its shelf layout. The layout is a tree of splits, which is how real wardrobes are built:
/// the box is divided side by side or top to bottom, and every part can be divided again. The leaves are shelves.
/// </summary>
public sealed class WardrobeDefinition
{
	public string Id { get; set; } = Guid.NewGuid().ToString("N");
	public string Name { get; set; } = "Wardrobe";

	/// <summary>Width / height of the drawn wardrobe.</summary>
	public double AspectRatio { get; set; } = 1.0;

	public LayoutNode Root { get; set; } = LayoutNode.NewShelf();

	/// <summary>All shelves in reading order (left to right, top to bottom within each part).</summary>
	[JsonIgnore]
	public List<LayoutNode> Shelves => Root.Leaves().ToList();

	public LayoutNode? FindShelf(string? shelfId) =>
		shelfId is null ? null : Root.Leaves().FirstOrDefault(s => s.Id == shelfId);

	/// <summary>The shelf's own name, or its number in reading order ("3").</summary>
	public string ShelfName(string? shelfId)
	{
		int number = 0;
		foreach (var shelf in Root.Leaves())
		{
			number++;
			if (shelf.Id == shelfId)
				return string.IsNullOrWhiteSpace(shelf.Name) ? number.ToString() : shelf.Name.Trim();
		}
		return "";
	}

	/// <summary>"Shelf 3", or the shelf's own name ("Shoes").</summary>
	public string ShelfTitle(string? shelfId)
	{
		var shelf = FindShelf(shelfId);
		if (shelf is null)
			return "";
		var name = ShelfName(shelfId);
		return string.IsNullOrWhiteSpace(shelf.Name) ? $"Shelf {name}" : name;
	}

	public WardrobeDefinition Clone() => new()
	{
		Id = Id,
		Name = Name,
		AspectRatio = AspectRatio,
		Root = Root.Clone(),
	};
}

public enum SplitDirection
{
	/// <summary>Children are placed next to each other (left to right).</summary>
	SideBySide,
	/// <summary>Children are placed on top of each other (top to bottom).</summary>
	Stacked,
}

/// <summary>
/// One part of a wardrobe. With no children it is a shelf (clothes are stored on it by <see cref="Id"/>);
/// otherwise it is divided into <see cref="Children"/> along <see cref="Direction"/>.
/// </summary>
public sealed class LayoutNode
{
	public string Id { get; set; } = Guid.NewGuid().ToString("N");

	/// <summary>Optional shelf name such as "Shoes". Empty = the shelf is numbered.</summary>
	public string Name { get; set; } = "";

	/// <summary>Share of the parent's space, relative to the other children.</summary>
	public double Weight { get; set; } = 1;

	public SplitDirection Direction { get; set; }

	public List<LayoutNode> Children { get; set; } = [];

	[JsonIgnore]
	public bool IsShelf => Children.Count == 0;

	public static LayoutNode NewShelf(double weight = 1) => new() { Weight = weight };

	public static LayoutNode Split(SplitDirection direction, params LayoutNode[] children) =>
		new() { Direction = direction, Children = [.. children] };

	public IEnumerable<LayoutNode> Leaves()
	{
		if (IsShelf)
		{
			yield return this;
			yield break;
		}
		foreach (var child in Children)
			foreach (var leaf in child.Leaves())
				yield return leaf;
	}

	/// <summary>Finds the node that directly contains <paramref name="node"/>.</summary>
	public LayoutNode? ParentOf(LayoutNode node)
	{
		foreach (var child in Children)
		{
			if (ReferenceEquals(child, node))
				return this;
			if (child.ParentOf(node) is { } found)
				return found;
		}
		return null;
	}

	public LayoutNode Clone() => new()
	{
		Id = Id,
		Name = Name,
		Weight = Weight,
		Direction = Direction,
		Children = Children.Select(c => c.Clone()).ToList(),
	};
}
