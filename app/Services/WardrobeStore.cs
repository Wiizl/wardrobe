using System.Text.Json;
using Wardrobe.Models;

namespace Wardrobe.Services;

/// <summary>
/// Owns the single JSON data file (wardrobes + clothing items) and the local image folder.
/// </summary>
public sealed class WardrobeStore(IImageResizer resizer)
{
	public const int ImageSize = 512;
	const string DataFileName = "wardrobe.json";
	const string SelectedWardrobeKey = "selected_wardrobe";

	readonly SemaphoreSlim _lock = new(1, 1);
	Task? _initTask;

	public static string ImagesDirectory => System.IO.Path.Combine(FileSystem.AppDataDirectory, "images");
	static string PendingDirectory => System.IO.Path.Combine(FileSystem.CacheDirectory, "pending-images");
	public static string DataFilePath => System.IO.Path.Combine(FileSystem.AppDataDirectory, DataFileName);

	public WardrobeData Data { get; private set; } = new();

	/// <summary>Raised after the user's data changed and was saved (used by cloud sync to schedule an upload).</summary>
	public event Action? Changed;

	public IReadOnlyList<WardrobeDefinition> Wardrobes => Data.Wardrobes;

	public bool IsEmpty => Data.Items.Count == 0 && Data.Saved.Count == 0;

	/// <summary>Saved items, newest first.</summary>
	public List<SavedItem> GetSavedItems() => Data.Saved.OrderByDescending(s => s.SavedAt).ToList();

	public string SelectedWardrobeId
	{
		get
		{
			var id = Preferences.Default.Get(SelectedWardrobeKey, "");
			return Data.Wardrobes.Any(w => w.Id == id) ? id : Data.Wardrobes.FirstOrDefault()?.Id ?? "";
		}
		set => Preferences.Default.Set(SelectedWardrobeKey, value);
	}

	public Task InitializeAsync() => _initTask ??= LoadAsync();

	public WardrobeDefinition? GetWardrobe(string? id) => Data.Wardrobes.FirstOrDefault(w => w.Id == id);

	public List<ClothingItem> GetItems(string wardrobeId, string shelfId) =>
		Data.Items
			.Where(i => i.WardrobeId == wardrobeId && i.ShelfId == shelfId)
			.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)
			.ToList();

	public Dictionary<string, int> GetShelfCounts(string wardrobeId) =>
		Data.Items
			.Where(i => i.WardrobeId == wardrobeId)
			.GroupBy(i => i.ShelfId)
			.ToDictionary(g => g.Key, g => g.Count());

	/// <summary>"Main wardrobe · Shelf 4" for an item.</summary>
	public string DescribeLocation(ClothingItem item)
	{
		var wardrobe = GetWardrobe(item.WardrobeId);
		if (wardrobe is null)
			return "";
		var shelf = wardrobe.ShelfTitle(item.ShelfId);
		return shelf.Length == 0 ? wardrobe.Name : $"{wardrobe.Name} · {shelf}";
	}

	/// <summary>
	/// Case-insensitive search. Every word of <paramref name="query"/> must appear in the item's name, type or color,
	/// so "blue shirt" finds blue shirts and "jea" finds jeans. An empty query returns everything.
	/// </summary>
	public List<ClothingItem> Search(string? query)
	{
		var words = (query ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		return Data.Items
			.Where(item => words.All(word => Matches(item, word)))
			.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)
			.ToList();
	}

	static bool Matches(ClothingItem item, string word)
	{
		static bool Has(string? text, string w) => text?.Contains(w, StringComparison.CurrentCultureIgnoreCase) == true;
		return Has(item.Name, word)
			|| Has(item.Type, word)
			|| Has(item.Notes, word)
			|| (item.Color is { } c && (Has(ClothingColors.DisplayName(c), word) || Has(c.ToString(), word)));
	}

	/// <summary>
	/// Resizes the picked image to fit 512×512 and stores it in a temporary location.
	/// It only becomes permanent when the item is saved.
	/// </summary>
	public async Task<string> ImportPendingImageAsync(Stream source)
	{
		Directory.CreateDirectory(PendingDirectory);
		var target = System.IO.Path.Combine(PendingDirectory, Guid.NewGuid().ToString("N"));
		return await resizer.ResizeAsync(source, target, ImageSize);
	}

	/// <summary>Adds or updates an item. <paramref name="pendingImagePath"/> replaces its image if set.</summary>
	public async Task SaveItemAsync(ClothingItem item, string? pendingImagePath)
	{
		await _lock.WaitAsync();
		try
		{
			string? oldImage = null;
			if (pendingImagePath is not null)
			{
				oldImage = item.ImageFileName;
				item.ImageFileName = KeepPendingImage(pendingImagePath);
			}

			var index = Data.Items.FindIndex(i => i.Id == item.Id);
			if (index >= 0)
				Data.Items[index] = item;
			else
				Data.Items.Add(item);

			await PersistAsync();
			DeleteImageFile(oldImage);
		}
		finally
		{
			_lock.Release();
		}
		Changed?.Invoke();
	}

	public async Task DeleteItemAsync(string itemId)
	{
		await _lock.WaitAsync();
		try
		{
			var item = Data.Items.FirstOrDefault(i => i.Id == itemId);
			if (item is null)
				return;
			Data.Items.Remove(item);
			await PersistAsync();
			DeleteImageFile(item.ImageFileName);
		}
		finally
		{
			_lock.Release();
		}
		Changed?.Invoke();
	}

	/// <summary>Adds or updates a saved item. <paramref name="pendingImagePath"/> replaces its photo if set.</summary>
	public async Task SaveSavedItemAsync(SavedItem saved, string? pendingImagePath)
	{
		await InitializeAsync();
		await _lock.WaitAsync();
		try
		{
			string? oldImage = null;
			if (pendingImagePath is not null)
			{
				oldImage = saved.ImageFileName;
				saved.ImageFileName = KeepPendingImage(pendingImagePath);
			}

			var index = Data.Saved.FindIndex(s => s.Id == saved.Id);
			if (index >= 0)
				Data.Saved[index] = saved;
			else
				Data.Saved.Add(saved);

			await PersistAsync();
			DeleteImageFile(oldImage);
		}
		finally
		{
			_lock.Release();
		}
		Changed?.Invoke();
	}

	public async Task DeleteSavedItemAsync(string id)
	{
		await _lock.WaitAsync();
		try
		{
			var saved = Data.Saved.FirstOrDefault(s => s.Id == id);
			if (saved is null)
				return;
			Data.Saved.Remove(saved);
			await PersistAsync();
			DeleteImageFile(saved.ImageFileName);
		}
		finally
		{
			_lock.Release();
		}
		Changed?.Invoke();
	}

	/// <summary>
	/// Adds or updates a wardrobe (name, shape and shelf layout). <paramref name="movedShelves"/> maps removed shelf ids
	/// to the shelf that took their place, so their clothes move along.
	/// </summary>
	public async Task SaveWardrobeAsync(WardrobeDefinition wardrobe, IReadOnlyDictionary<string, string> movedShelves)
	{
		await _lock.WaitAsync();
		try
		{
			var index = Data.Wardrobes.FindIndex(w => w.Id == wardrobe.Id);
			if (index >= 0)
				Data.Wardrobes[index] = wardrobe;
			else
				Data.Wardrobes.Add(wardrobe);

			foreach (var item in Data.Items.Where(i => i.WardrobeId == wardrobe.Id))
			{
				// follow the chain: a shelf can be removed into one that was removed later
				var shelfId = item.ShelfId;
				for (int guard = 0; guard < 100 && movedShelves.TryGetValue(shelfId, out var next); guard++)
					shelfId = next;
				item.ShelfId = shelfId;
			}
			FixOrphans(Data);
			await PersistAsync();
		}
		finally
		{
			_lock.Release();
		}
		Changed?.Invoke();
	}

	/// <summary>Deletes a wardrobe together with its clothes and their photos.</summary>
	public async Task DeleteWardrobeAsync(string wardrobeId)
	{
		List<ClothingItem> removed;
		await _lock.WaitAsync();
		try
		{
			Data.Wardrobes.RemoveAll(w => w.Id == wardrobeId);
			removed = Data.Items.Where(i => i.WardrobeId == wardrobeId).ToList();
			Data.Items.RemoveAll(i => i.WardrobeId == wardrobeId);
			await PersistAsync();
		}
		finally
		{
			_lock.Release();
		}
		foreach (var item in removed)
			DeleteImageFile(item.ImageFileName);
		Changed?.Invoke();
	}

	public async Task SetColorSchemeAsync(string scheme)
	{
		await InitializeAsync();
		await _lock.WaitAsync();
		try
		{
			Data.ColorScheme = scheme;
			await PersistAsync();
		}
		finally
		{
			_lock.Release();
		}
		Changed?.Invoke();
	}

	public int CountItems(string wardrobeId) => Data.Items.Count(i => i.WardrobeId == wardrobeId);

	/// <summary>The data file's current content plus the photo file names it uses (for uploading a backup).</summary>
	public async Task<(string Json, HashSet<string> Images)> SnapshotAsync()
	{
		await InitializeAsync();
		await _lock.WaitAsync();
		try
		{
			var json = JsonSerializer.Serialize(Data, WardrobeJsonContext.Default.WardrobeData);
			var images = Data.Items.Select(i => i.ImageFileName)
				.Concat(Data.Saved.Select(s => s.ImageFileName))
				.OfType<string>()
				.ToHashSet();
			return (json, images);
		}
		finally
		{
			_lock.Release();
		}
	}

	/// <summary>Replaces everything with a downloaded backup. Throws (and changes nothing) if it is not valid data.</summary>
	public async Task ReplaceWithAsync(string json)
	{
		var data = JsonSerializer.Deserialize(json, WardrobeJsonContext.Default.WardrobeData)
			?? throw new InvalidDataException("The backup is empty.");

		await InitializeAsync();
		await _lock.WaitAsync();
		try
		{
			Migrate(data);
			Data = data;
			await PersistAsync();
		}
		finally
		{
			_lock.Release();
		}
	}

	async Task LoadAsync()
	{
		await _lock.WaitAsync();
		try
		{
			if (File.Exists(DataFilePath))
			{
				await using var stream = File.OpenRead(DataFilePath);
				Data = await JsonSerializer.DeserializeAsync(stream, WardrobeJsonContext.Default.WardrobeData) ?? new WardrobeData();
			}

			var isNew = !File.Exists(DataFilePath);
			if (isNew)
				Data.Wardrobes.AddRange(DefaultWardrobes.Create());
			if (Migrate(Data) || isNew)
				await PersistAsync();
		}
		finally
		{
			_lock.Release();
		}
	}

	/// <summary>
	/// Data from app version 1 stored shelves in a fixed grid. Those wardrobes get the same layout as a split tree
	/// (same shelf ids, so clothes stay where they were); unknown ones get a single shelf. Returns true if changed.
	/// </summary>
	static bool Migrate(WardrobeData data)
	{
		if (data.Version >= WardrobeData.CurrentVersion)
			return false;

		var defaults = DefaultWardrobes.Create().ToDictionary(w => w.Id);
		for (int i = 0; i < data.Wardrobes.Count; i++)
		{
			var old = data.Wardrobes[i];
			if (defaults.TryGetValue(old.Id, out var layout))
			{
				layout.Name = old.Name;
				data.Wardrobes[i] = layout;
			}
		}
		FixOrphans(data);
		data.Version = WardrobeData.CurrentVersion;
		return true;
	}

	/// <summary>Items whose wardrobe or shelf no longer exists go to the first shelf of their (or the first) wardrobe.</summary>
	static void FixOrphans(WardrobeData data)
	{
		foreach (var item in data.Items)
		{
			var wardrobe = data.Wardrobes.FirstOrDefault(w => w.Id == item.WardrobeId) ?? data.Wardrobes.FirstOrDefault();
			if (wardrobe is null)
				continue;
			item.WardrobeId = wardrobe.Id;
			if (wardrobe.FindShelf(item.ShelfId) is null)
				item.ShelfId = wardrobe.Shelves[0].Id;
		}
	}

	async Task PersistAsync()
	{
		Directory.CreateDirectory(FileSystem.AppDataDirectory);
		var tmp = DataFilePath + ".tmp";
		await using (var stream = File.Create(tmp))
		{
			await JsonSerializer.SerializeAsync(stream, Data, WardrobeJsonContext.Default.WardrobeData);
		}
		File.Move(tmp, DataFilePath, overwrite: true);
	}

	/// <summary>Moves a resized photo from the temporary folder into the images folder; returns its new file name.</summary>
	static string KeepPendingImage(string pendingImagePath)
	{
		Directory.CreateDirectory(ImagesDirectory);
		var fileName = Guid.NewGuid().ToString("N") + System.IO.Path.GetExtension(pendingImagePath);
		File.Move(pendingImagePath, System.IO.Path.Combine(ImagesDirectory, fileName));
		return fileName;
	}

	static void DeleteImageFile(string? fileName)
	{
		if (string.IsNullOrEmpty(fileName))
			return;
		try
		{
			File.Delete(System.IO.Path.Combine(ImagesDirectory, fileName));
		}
		catch (IOException)
		{
			// Not critical – an orphaned image only wastes space.
		}
	}
}
