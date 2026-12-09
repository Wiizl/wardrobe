using Wardrobe.Controls;
using Wardrobe.Models;
using Wardrobe.Services;

namespace Wardrobe.Pages;

/// <summary>One row in the search results: the item and where it is.</summary>
public sealed record SearchResult(ClothingItem Item, string Location);

/// <summary>Finds clothes in every wardrobe by (part of) name, type or color, case-insensitive.</summary>
public partial class SearchPage : ContentPage
{
	readonly WardrobeStore _store;
	CancellationTokenSource? _typing;

	public SearchPage(WardrobeStore store)
	{
		_store = store;
		InitializeComponent();
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();
		await _store.InitializeAsync();
		RunSearch();   // items may have been edited or deleted since last time
	}

	void OnSearchTextChanged(object? sender, TextChangedEventArgs e)
	{
		// short pause so fast typing doesn't redo the search on every letter
		_typing?.Cancel();
		var cts = _typing = new CancellationTokenSource();
		Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(150), () =>
		{
			if (!cts.IsCancellationRequested)
				RunSearch();
		});
	}

	void RunSearch()
	{
		var query = SearchEntry.Text?.Trim() ?? "";
		var results = _store.Search(query).Select(i => new SearchResult(i, _store.DescribeLocation(i))).ToList();
		ResultsView.ItemsSource = results;

		var total = _store.Data.Items.Count;
		Header.Subtitle = query.Length == 0
			? (total == 1 ? "1 item in all wardrobes" : $"{total} items in all wardrobes")
			: (results.Count == 1 ? "1 match" : $"{results.Count} matches");

		if (total == 0)
		{
			EmptyTitle.Text = "No clothes yet";
			EmptyText.Text = "Add clothes in the Wardrobe tab, then find them here.";
		}
		else
		{
			EmptyTitle.Text = "Nothing found";
			EmptyText.Text = "Try part of a name, a type like \"jeans\" or a color like \"blue\".";
		}
	}

	async void OnResultTapped(object? sender, TappedEventArgs e)
	{
		if ((sender as BindableObject)?.BindingContext is not SearchResult result)
			return;
		SearchEntry.Unfocus();
		var item = result.Item;
		await Navigation.PushAsync(new ItemEditPage(_store, item, item.WardrobeId, item.ShelfId));
	}

	void OnSearchFocusChanged(object? sender, FocusEventArgs e) => ViewHelpers.OutlineParentOnFocus(sender, e);
}
