namespace Wardrobe.Models;

/// <summary>Root object of the single JSON data file.</summary>
public sealed class WardrobeData
{
	public int Version { get; set; } = CurrentVersion;

	/// <summary>2 = shelf layouts are split trees (version 1 used a fixed grid).</summary>
	public const int CurrentVersion = 2;

	public List<WardrobeDefinition> Wardrobes { get; set; } = [];
	public List<ClothingItem> Items { get; set; } = [];
}
