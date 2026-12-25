using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace MacOS.Sample.Pages;

/// <summary>
/// A window with a Window.TitleBar. With an empty toolbar the TitleBar is inline, behind the traffic lights; a
/// toolbar item moves it to a row below the toolbar.
/// </summary>
class TitleBarWindowPage : ContentPage
{
	readonly Label _status = new() { Text = "Drag the empty part of the title bar, or double-click it." };
	readonly ToolbarItem _toolbarItem;

	TitleBarWindowPage()
	{
		Title = "TitleBar demo";
		_toolbarItem = new ToolbarItem { Text = "Toolbar item", Command = new Command(() => Report("Toolbar item clicked")) };

		Content = new VerticalStackLayout
		{
			Padding = 24,
			Spacing = 12,
			Children =
			{
				new Label { Text = "Window.TitleBar", FontSize = 24, FontAttributes = FontAttributes.Bold },
				_status,
				Button("Toggle toolbar item (inline ↔ stacked)", () =>
				{
					if (ToolbarItems.Contains(_toolbarItem))
						ToolbarItems.Remove(_toolbarItem);
					else
						ToolbarItems.Add(_toolbarItem);
				}),
				Button("Toggle right-to-left", () =>
				{
					if (Window is { } window)
						window.FlowDirection = window.FlowDirection == FlowDirection.RightToLeft ? FlowDirection.LeftToRight : FlowDirection.RightToLeft;
				}),
				Button("Hide the TitleBar for 3 seconds", () =>
				{
					if (Window?.TitleBar is TitleBar titleBar)
					{
						titleBar.IsVisible = false;
						Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(3), () => titleBar.IsVisible = true);
					}
				}),
			},
		};
	}

	public static Window CreateWindow()
	{
		var page = new TitleBarWindowPage();
		var search = new SearchBar { Placeholder = "Search", WidthRequest = 240, VerticalOptions = LayoutOptions.Center };
		search.SearchButtonPressed += (_, _) => page.Report($"Searched for \"{search.Text}\"");
		var titleBar = new TitleBar
		{
			Title = "TitleBar demo",
			Subtitle = "Window.TitleBar on AppKit",
			BackgroundColor = Color.FromArgb("#2B6CB0"),
			ForegroundColor = Colors.White,
			LeadingContent = new Button { Text = "Back", Command = new Command(() => page.Report("Back clicked")) },
			Content = search,
			TrailingContent = new Button { Text = "Account", Command = new Command(() => page.Report("Account clicked")) },
			HeightRequest = 44,
		};
		return new Window(page) { Title = "TitleBar demo", TitleBar = titleBar, Width = 900, Height = 520 };
	}

	void Report(string text) => _status.Text = text;

	static Button Button(string text, Action action)
	{
		var button = new Button { Text = text, HorizontalOptions = LayoutOptions.Start };
		button.Clicked += (_, _) => action();
		return button;
	}
}
