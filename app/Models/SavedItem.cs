using System.Globalization;
using System.Text.Json.Serialization;
using Wardrobe.Services;

namespace Wardrobe.Models;

/// <summary>Something seen in a shop (or anywhere) that you don't own but might buy later: a photo plus notes.</summary>
public sealed class SavedItem
{
	public string Id { get; set; } = Guid.NewGuid().ToString("N");

	/// <summary>File name inside the app's images folder, stored the same way as clothing photos.</summary>
	public string? ImageFileName { get; set; }

	/// <summary>Free text: store, price, what it would go with...</summary>
	public string Notes { get; set; } = "";

	public DateTimeOffset SavedAt { get; set; } = DateTimeOffset.Now;

	[JsonIgnore]
	public string? ImagePath => string.IsNullOrEmpty(ImageFileName)
		? null
		: Path.Combine(WardrobeStore.ImagesDirectory, ImageFileName);

	/// <summary>First line of the notes, shown as the list title.</summary>
	[JsonIgnore]
	public string Title
	{
		get
		{
			var first = Notes.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
			return string.IsNullOrEmpty(first) ? "No notes" : first;
		}
	}

	/// <summary>The rest of the notes on one line, shown under the title.</summary>
	[JsonIgnore]
	public string MoreNotes => string.Join(" · ",
		Notes.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Skip(1));

	[JsonIgnore]
	public bool HasMoreNotes => MoreNotes.Length > 0;

	[JsonIgnore]
	public string SavedText => "Saved " + SavedAt.LocalDateTime.ToString("d MMM yyyy", CultureInfo.InvariantCulture);

	public SavedItem Clone() => (SavedItem)MemberwiseClone();
}
