using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Hosting.WPF;
using Microsoft.Maui.Dispatching;
using Microsoft.Maui.Handlers.WPF;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platforms.Windows.WPF;
using Microsoft.Maui.WPF;
using MauiColors = Microsoft.Maui.Graphics.Colors;
using Colors = System.Windows.Media.Colors;
using Color = System.Windows.Media.Color;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;
using WBorder = System.Windows.Controls.Border;
using WGrid = System.Windows.Controls.Grid;
using WImage = System.Windows.Controls.Image;
using WTabControl = System.Windows.Controls.TabControl;
using WTabItem = System.Windows.Controls.TabItem;

namespace HandlerTests;

// #961 D27: Shell tabs showed titles only - no icons and no TabBar* colours.
[Collection("Shell handlers")]
public class ShellTabBarAppearanceTests
{
	[Fact]
	public void Tabs_ShowSectionIcons()
	{
		RunShell((shell, handler, tabs) =>
		{
			foreach (var tab in tabs.Items.Cast<WTabItem>())
			{
				Assert.NotNull(tab.HeaderTemplate);
				var header = (System.Windows.Controls.Panel)tab.HeaderTemplate.LoadContent();
				var image = Assert.IsType<WImage>(header.Children[0]);
				Assert.NotNull(image.Source);
				Assert.IsType<string>(tab.Header);
			}
		});
	}

	[Fact]
	public void TabBarColours_PaintBarAndTabs_AndFollowRuntimeChanges()
	{
		RunShell((shell, handler, tabs) =>
		{
			var bar = TabBarBackground(handler);
			Assert.Equal(System.Windows.Visibility.Visible, bar.Visibility);
			Assert.Equal(Colors.Red, ((SolidColorBrush)bar.Background).Color);

			var items = tabs.Items.Cast<WTabItem>().ToArray();
			Assert.True(items[0].IsSelected);
			Assert.Equal(Colors.Blue, ((SolidColorBrush)items[0].Foreground).Color);
			Assert.Equal(Colors.Gray, ((SolidColorBrush)items[1].Foreground).Color);
			// The strip paints the colour once; tabs stay see-through (but hit-testable) so a
			// translucent colour is not doubled under them.
			Assert.All(items, tab => Assert.Equal(Colors.Transparent, ((SolidColorBrush)tab.Background).Color));

			Shell.SetTabBarBackgroundColor(shell, MauiColors.Green);
			Assert.Equal(Color.FromRgb(0, 128, 0), ((SolidColorBrush)bar.Background).Color);

			shell.CurrentItem.CurrentItem = shell.CurrentItem.Items[1];
			handler.UpdateValue(nameof(Shell.CurrentItem));
			Assert.Equal(Colors.Gray, ((SolidColorBrush)items[0].Foreground).Color);
			Assert.Equal(Colors.Blue, ((SolidColorBrush)items[1].Foreground).Color);
		}, colours: true);
	}

	[Fact]
	public void DisabledTab_UsesShellDisabledColour_AndRestoresWhenReenabled()
	{
		RunShell((shell, handler, tabs) =>
		{
			Shell.SetDisabledColor(shell, MauiColors.Orange);
			var items = tabs.Items.Cast<WTabItem>().ToArray();
			var section = (ShellSection)items[1].Tag;

			section.IsEnabled = false;
			Assert.False(items[1].IsEnabled);
			Assert.Equal(Color.FromRgb(255, 165, 0), ((SolidColorBrush)items[1].Foreground).Color);

			section.IsEnabled = true;
			Assert.True(items[1].IsEnabled);
			Assert.Equal(Colors.Gray, ((SolidColorBrush)items[1].Foreground).Color);
		}, colours: true);
	}

	[Fact]
	public void TabBar_WithoutColours_KeepsDefaultTabTemplate()
	{
		RunShell((shell, handler, tabs) =>
		{
			Assert.All(tabs.Items.Cast<WTabItem>(), tab =>
			{
				Assert.Equal(System.Windows.DependencyProperty.UnsetValue, tab.ReadLocalValue(System.Windows.Controls.Control.TemplateProperty));
				Assert.Equal(System.Windows.DependencyProperty.UnsetValue, tab.ReadLocalValue(System.Windows.Controls.Control.ForegroundProperty));
			});
			Assert.Null(TabBarBackground(handler).Background);
		});
	}

	[Fact]
	public void TabBarColours_Cleared_RestoreDefaultTabTemplate()
	{
		RunShell((shell, handler, tabs) =>
		{
			Assert.All(tabs.Items.Cast<WTabItem>(), tab => Assert.NotNull(tab.ReadLocalValue(System.Windows.Controls.Control.TemplateProperty) as System.Windows.Controls.ControlTemplate));
			shell.ClearValue(Shell.TabBarBackgroundColorProperty);
			shell.ClearValue(Shell.TabBarTitleColorProperty);
			shell.ClearValue(Shell.TabBarUnselectedColorProperty);
			Assert.All(tabs.Items.Cast<WTabItem>(), tab =>
			{
				Assert.Equal(System.Windows.DependencyProperty.UnsetValue, tab.ReadLocalValue(System.Windows.Controls.Control.TemplateProperty));
				Assert.NotNull(tab.Template);
			});
		}, colours: true);
	}

	[Fact]
	public void TabBarColour_SetOnCurrentPage_AppliesWithoutNavigation()
	{
		RunShell((shell, handler, tabs) =>
		{
			Shell.SetTabBarBackgroundColor(shell.CurrentPage, MauiColors.Purple);
			Assert.Equal(Color.FromRgb(128, 0, 128), ((SolidColorBrush)TabBarBackground(handler).Background).Color);
		}, colours: true);
	}

	[Fact]
	public void TabBarColour_SetOnShellContent_WinsOverSection()
	{
		RunShell((shell, handler, tabs) =>
		{
			var section = shell.CurrentItem.CurrentItem;
			Shell.SetTabBarBackgroundColor(section, MauiColors.Green);
			Shell.SetTabBarBackgroundColor(section.CurrentItem, MauiColors.Purple);
			Assert.Equal(Color.FromRgb(128, 0, 128), ((SolidColorBrush)TabBarBackground(handler).Background).Color);
		}, colours: true);
	}

	[Fact]
	public void TabBarDisabledColour_AppliesToDisabledTab()
	{
		RunShell((shell, handler, tabs) =>
		{
			var items = tabs.Items.Cast<WTabItem>().ToArray();
			Assert.False(items[1].IsEnabled);
			Assert.Equal(Colors.Orange, ((SolidColorBrush)items[1].Foreground).Color);
		}, colours: true, disableSecond: true);
	}

	static void RunShell(Action<Shell, ShellHandler, WTabControl> test, bool colours = false, bool disableSecond = false)
	{
		StaHelper.RunOnSta(() =>
		{
			_ = System.Windows.Threading.Dispatcher.CurrentDispatcher;
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			using var app = MauiApp.CreateBuilder().UseMauiAppWPF<Application>().Build();
			var shell = new Shell
			{
				Items =
				{
					new TabBar
					{
						Items =
						{
							Section("One", "\u2605"),
							Section("Two", "\u2665"),
						},
					},
				},
			};
			if (colours)
			{
				Shell.SetTabBarBackgroundColor(shell, MauiColors.Red);
				Shell.SetTabBarTitleColor(shell, MauiColors.Blue);
				Shell.SetTabBarUnselectedColor(shell, MauiColors.Gray);
			}
			if (disableSecond)
			{
				((ShellSection)shell.Items[0].Items[1]).IsEnabled = false;
				Shell.SetTabBarDisabledColor(shell, MauiColors.Orange);
			}
			var handler = new ShellHandler();
			handler.SetMauiContext(new WPFMauiContext(app.Services));
			try
			{
				handler.SetVirtualView(shell);
				handler.UpdateValue(nameof(Shell.CurrentItem));
				var tabs = MainGrid(handler).Children.OfType<WTabControl>().Single();
				Assert.Equal(2, tabs.Items.Count);
				test(shell, handler, tabs);
			}
			finally
			{
				((IElementHandler)handler).DisconnectHandler();
			}
		});
	}

	static Tab Section(string title, string glyph) => new()
	{
		Title = title,
		Icon = new FontImageSource { Glyph = glyph, FontFamily = "Segoe UI Symbol", Color = MauiColors.Black, Size = 16 },
		Items = { new ShellContent { Content = new ContentPage { Title = title } } },
	};

	static WGrid MainGrid(ShellHandler handler) => (WGrid)handler.PlatformView.Children[1];

	static WBorder TabBarBackground(ShellHandler handler) =>
		MainGrid(handler).Children.OfType<WBorder>().Single(border => WGrid.GetRow(border) == 1);
}
