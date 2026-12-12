namespace Wardrobe.Models;

public static class ClothingTypes
{
	/// <summary>Types grouped the way people look for them; the type picker shows these groups as chips.</summary>
	public static readonly IReadOnlyList<(string Group, IReadOnlyList<string> Types)> Groups =
	[
		("Tops", ["T-shirt", "Shirt", "Blouse", "Top", "Sweater", "Hoodie", "Cardigan"]),
		("Bottoms", ["Trousers", "Jeans", "Shorts", "Skirt", "Leggings"]),
		("Dresses & outerwear", ["Dress", "Suit", "Blazer", "Jacket", "Coat"]),
		("Underwear & sport", ["Underwear", "Socks", "Sleepwear", "Swimwear", "Sportswear"]),
		("Shoes, accessories & more", ["Shoes", "Hat", "Scarf", "Accessory", "Bedding", "Towel", "Other"]),
	];

	/// <summary>All types, ordered alphabetically.</summary>
	public static readonly IReadOnlyList<string> All = Groups
		.SelectMany(g => g.Types)
		.OrderBy(t => t, StringComparer.CurrentCultureIgnoreCase)
		.ToList();
}
