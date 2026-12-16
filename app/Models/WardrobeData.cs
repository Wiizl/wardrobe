namespace Wardrobe.Models;

/// <summary>Root object of the single JSON data file.</summary>
public sealed class WardrobeData
{
	public int Version { get; set; } = CurrentVersion;

	/// <summary>2 = shelf layouts are split trees (version 1 used a fixed grid).</summary>
	public const int CurrentVersion = 2;

	public List<WardrobeDefinition> Wardrobes { get; set; } = [];
	public List<ClothingItem> Items { get; set; } = [];

	/// <summary>Things you don't own but might buy later (the Saved tab).</summary>
	public List<SavedItem> Saved { get; set; } = [];

	/// <summary>App colors: "red" (matches the splash, default) or "system". Backed up with the rest so a new phone looks the same.</summary>
	public string ColorScheme { get; set; } = ColorSchemes.Red;
}
