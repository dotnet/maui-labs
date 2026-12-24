using System.Collections.ObjectModel;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platform;
using Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Tests;

[Collection("GTK runtime")]
public class IndicatorViewTemplateTests
{
	[GtkRuntimeFact]
	public void CustomLayouts_KeepTheirChildrenAndItemsSource()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var context = new GtkMauiContext(app.Services);
		foreach (var custom in new StackLayout[] { new ResetLayout(), new StackLayout() })
		{
			var child = new Label { Text = "App-owned" };
			custom.Children.Add(child);
			var items = new ObservableCollection<string> { "first", "second" };
			var indicator = new IndicatorView
			{
				ItemsSource = items,
				IndicatorTemplate = new DataTemplate(() => new Label()),
				IndicatorLayout = custom
			};
			_ = indicator.ToPlatform(context);
			try
			{
				items[0] = "changed";
				indicator.ItemsSource = new[] { "replacement" };
				Assert.Same(child, Assert.Single(custom.Children));
				Assert.Null(BindableLayout.GetItemsSource(custom));
				if (custom is ResetLayout reset)
					Assert.Equal(0, reset.ResetCalls);
			}
			finally
			{
				indicator.Handler?.DisconnectHandler();
			}
		}
	}

	sealed class ResetLayout : StackLayout
	{
		public int ResetCalls { get; private set; }
		public void ResetIndicators() => ResetCalls++;
	}

	[GtkRuntimeFact]
	public void Template_RendersBoundIndicators_TracksSelectionAndItems_AndReturnsToDots()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var context = new GtkMauiContext(app.Services);
		var items = new ObservableCollection<string> { "first", "second" };
		var roots = new List<Border>();
		var indicator = new IndicatorView { ItemsSource = items, HideSingle = false };
		indicator.IndicatorTemplate = new DataTemplate(() =>
		{
			var root = new Border { WidthRequest = 8, HeightRequest = 8 };
			var selected = new VisualState { Name = "Selected" };
			selected.Setters.Add(new Setter { Property = VisualElement.WidthRequestProperty, Value = 24.0 });
			VisualStateManager.SetVisualStateGroups(root,
			[
				new VisualStateGroup { Name = "CommonStates", States = { new VisualState { Name = "Normal" }, selected } }
			]);
			roots.Add(root);
			return root;
		});
		var native = (Gtk.Box)indicator.ToPlatform(context);
		try
		{
			Assert.Equal(2, roots.Count);
			Assert.Equal(new[] { "first", "second" }, roots.Select(root => root.BindingContext));
			Assert.All(roots, root => Assert.NotNull(root.Handler));
			Assert.IsNotType<Gtk.DrawingArea>(native.GetFirstChild());
			Assert.Equal("Selected", VisualStateManager.GetVisualStateGroups(roots[0])[0].CurrentState?.Name);
			Assert.Equal(24, roots[0].WidthRequest);
			indicator.Position = 1;
			Assert.Equal(8, roots[0].WidthRequest);
			Assert.Equal(24, roots[1].WidthRequest);

			items.Add("third");
			Assert.Equal(3, roots.Count);
			Assert.Equal("third", roots[2].BindingContext);
			indicator.Position = 2;
			Assert.Equal(24, roots[2].WidthRequest);
			items[0] = "updated";
			Assert.Equal("updated", ((View)((Layout)indicator.IndicatorLayout).Children[0]).BindingContext);

			indicator.ItemsSource = new ObservableCollection<string> { "replacement", "again", "last" };
			Assert.Equal(new[] { "replacement", "again", "last" },
				((Layout)indicator.IndicatorLayout).Children.Select(child => ((View)child).BindingContext));
			indicator.IndicatorTemplate = null;
			Assert.IsType<Gtk.DrawingArea>(native.GetFirstChild());
			Assert.Equal(3, indicator.Count);
		}
		finally
		{
			indicator.Handler?.DisconnectHandler();
		}
	}
}
