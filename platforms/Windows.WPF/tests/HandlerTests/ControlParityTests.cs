using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Hosting.WPF;
using Microsoft.Maui.Dispatching;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platform;
using Microsoft.Maui.Platforms.Windows.WPF;
using Microsoft.Maui.WPF;
using AutomationProperties = System.Windows.Automation.AutomationProperties;
using System.Windows.Media;
using WTextBlock = System.Windows.Controls.TextBlock;
using WTextBox = System.Windows.Controls.TextBox;
using WBrush = System.Windows.Media.SolidColorBrush;

namespace HandlerTests;

[Collection("CollectionView native lifecycle")]
public class ControlParityTests
{
	[Fact]
	public void Label_BackgroundColor_ReachesTextBlock()
	{
		var label = new Label { Text = "Badge", BackgroundColor = Microsoft.Maui.Graphics.Colors.Navy };
		Run(label, native =>
		{
			var textBlock = Assert.IsType<WTextBlock>(native);
			Assert.Equal(System.Windows.Media.Colors.Navy, Assert.IsType<WBrush>(textBlock.Background).Color);
			label.BackgroundColor = Microsoft.Maui.Graphics.Colors.Red;
			Assert.Equal(System.Windows.Media.Colors.Red, Assert.IsType<WBrush>(textBlock.Background).Color);
			label.BackgroundColor = null;
			Assert.Null(textBlock.Background);
		});
	}

	[Fact]
	public void SearchBar_BackgroundAndSemantics_ReachEditableTextBox()
	{
		var search = new SearchBar { Text = "Query", BackgroundColor = Microsoft.Maui.Graphics.Colors.Navy };
		SemanticProperties.SetDescription(search, "Search the tree");
		SemanticProperties.SetHint(search, "Enter a name");
		Run(search, native =>
		{
			var textBox = Assert.Single(Descendants(native).OfType<WTextBox>());
			Assert.Equal(System.Windows.Media.Colors.Navy, Assert.IsType<WBrush>(textBox.Background).Color);
			Assert.Equal("Search the tree", AutomationProperties.GetName(textBox));
			Assert.Equal("Enter a name", AutomationProperties.GetHelpText(textBox));
			search.BackgroundColor = null;
			Assert.Equal(System.Windows.Media.Colors.White, Assert.IsType<WBrush>(textBox.Background).Color);
			SemanticProperties.SetDescription(search, "Updated search");
			Assert.Equal("Updated search", AutomationProperties.GetName(textBox));
			SemanticProperties.SetDescription(search, null);
			SemanticProperties.SetHint(search, null);
			Assert.Equal(string.Empty, AutomationProperties.GetName(textBox));
			Assert.Equal(string.Empty, AutomationProperties.GetHelpText(textBox));
		});
	}

	[Fact]
	public void Switch_DefaultColors_CanRenderOnSeparateDispatchers()
	{
		for (var iteration = 0; iteration < 2; iteration++)
			Run(new Switch { IsToggled = true }, native =>
			{
				var control = Assert.IsAssignableFrom<System.Windows.Controls.Primitives.ToggleButton>(native);
				control.ApplyTemplate();
				control.Measure(new System.Windows.Size(100, 100));
				control.Arrange(new System.Windows.Rect(0, 0, 100, 100));
			});
	}

	[Fact]
	public void SearchBar_Semantics_ReachEditableTextBoxWithoutBackground()
	{
		var search = new SearchBar();
		SemanticProperties.SetDescription(search, "Search the tree");
		SemanticProperties.SetHint(search, "Enter a name");
		Run(search, native =>
		{
			var textBox = Assert.Single(Descendants(native).OfType<WTextBox>());
			Assert.Equal("Search the tree", AutomationProperties.GetName(textBox));
			Assert.Equal("Enter a name", AutomationProperties.GetHelpText(textBox));
		});
	}

	[Fact]
	public void Switch_ThumbColor_ReachesDrawnTemplateWithoutOnColor()
	{
		Run(new Switch { ThumbColor = Microsoft.Maui.Graphics.Colors.Yellow }, native =>
		{
			var control = Assert.IsAssignableFrom<System.Windows.Controls.Primitives.ToggleButton>(native);
			control.ApplyTemplate();
			var thumb = Assert.Single(Descendants(native).OfType<System.Windows.Shapes.Ellipse>());
			Assert.Equal(System.Windows.Media.Colors.Yellow, Assert.IsType<WBrush>(thumb.Fill).Color);
		});
	}

	[Fact]
	public void SearchBar_TranslucentBackground_IsPaintedOnce()
	{
		var search = new SearchBar { BackgroundColor = new Microsoft.Maui.Graphics.Color(0, 0, 0.5f, 0.5f) };
		Run(search, native =>
		{
			var host = new System.Windows.Controls.Grid { Background = System.Windows.Media.Brushes.White };
			host.Children.Add(native);
			host.Measure(new System.Windows.Size(200, 50));
			host.Arrange(new System.Windows.Rect(0, 0, 200, 50));
			host.UpdateLayout();
			var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(
				200, 50, 96, 96, PixelFormats.Pbgra32);
			bitmap.Render(host);
			var pixel = new byte[4];
			bitmap.CopyPixels(new System.Windows.Int32Rect(8, 25, 1, 1), pixel, 4, 0);
			Assert.InRange(pixel[2], 127, 129);
			Assert.InRange(pixel[1], 127, 129);
			Assert.InRange(pixel[0], 190, 193);
			Assert.Equal(255, pixel[3]);
		});
	}

	[Fact]
	public void Switch_OnAndThumbColors_ReachDrawnTemplate()
	{
		var toggle = new Switch
		{
			IsToggled = true,
			OnColor = Microsoft.Maui.Graphics.Colors.Red,
			ThumbColor = Microsoft.Maui.Graphics.Colors.Yellow,
		};
		Run(toggle, native =>
		{
			var control = Assert.IsAssignableFrom<System.Windows.Controls.Primitives.ToggleButton>(native);
			control.ApplyTemplate();
			control.Measure(new System.Windows.Size(100, 100));
			control.Arrange(new System.Windows.Rect(0, 0, 100, 100));
			var track = Assert.Single(Descendants(native).OfType<System.Windows.Controls.Border>());
			var thumb = Assert.Single(Descendants(native).OfType<System.Windows.Shapes.Ellipse>());
			Assert.Equal(System.Windows.Media.Colors.Red, Assert.IsType<WBrush>(track.Background).Color);
			Assert.Equal(System.Windows.Media.Colors.Yellow, Assert.IsType<WBrush>(thumb.Fill).Color);
			toggle.OnColor = Microsoft.Maui.Graphics.Colors.Blue;
			toggle.ThumbColor = Microsoft.Maui.Graphics.Colors.Red;
			Assert.Equal(System.Windows.Media.Colors.Blue, Assert.IsType<WBrush>(track.Background).Color);
			Assert.Equal(System.Windows.Media.Colors.Red, Assert.IsType<WBrush>(thumb.Fill).Color);
			toggle.IsToggled = false;
			Assert.NotEqual(System.Windows.Media.Colors.Blue, Assert.IsType<WBrush>(track.Background).Color);
			toggle.IsToggled = true;
			Assert.Equal(System.Windows.Media.Colors.Blue, Assert.IsType<WBrush>(track.Background).Color);
			toggle.BackgroundColor = Microsoft.Maui.Graphics.Colors.Transparent;
			Assert.Equal(System.Windows.Media.Colors.Blue, Assert.IsType<WBrush>(track.Background).Color);
			toggle.OnColor = null;
			toggle.ThumbColor = null;
			Assert.NotEqual(System.Windows.Media.Colors.Blue, Assert.IsType<WBrush>(track.Background).Color);
			Assert.Equal(System.Windows.Media.Colors.White, Assert.IsType<WBrush>(thumb.Fill).Color);
		});
	}

	[Fact]
	public void Button_DefaultTemplate_KeepsBackgroundOnHoverAndMatchesWinUISize()
	{
		var button = new Button { Text = "Navy button", BackgroundColor = Microsoft.Maui.Graphics.Colors.Navy, TextColor = Microsoft.Maui.Graphics.Colors.White };
		Run(button, native =>
		{
			var control = Assert.IsType<System.Windows.Controls.Button>(native);
			control.ApplyTemplate();
			control.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
			control.Arrange(new System.Windows.Rect(control.DesiredSize));
			Assert.Equal(new System.Windows.Thickness(11, 5, 11, 6), control.Padding);
			Assert.InRange(control.DesiredSize.Height, 31, 33);

			var chrome = (System.Windows.Controls.Border)control.Template.FindName("Bd", control);
			Assert.Equal(System.Windows.Media.Colors.Navy, Assert.IsType<WBrush>(chrome.Background).Color);
			Assert.Equal(new System.Windows.CornerRadius(4), chrome.CornerRadius);
			// The Aero2 template swaps in its own light-blue brush on hover; the template must not.
			Assert.DoesNotContain(control.Template.Triggers.OfType<System.Windows.Trigger>().SelectMany(t => t.Setters.OfType<System.Windows.Setter>()),
				s => s.Property == System.Windows.Controls.Border.BackgroundProperty);

			button.CornerRadius = 10;
			button.Padding = new Thickness(20);
			Assert.Equal(new System.Windows.CornerRadius(10), chrome.CornerRadius);
			Assert.Equal(new System.Windows.Thickness(20), control.Padding);
			button.BackgroundColor = null;
			Assert.NotEqual(System.Windows.Media.Colors.Navy, (chrome.Background as WBrush)?.Color);
		});
	}

	[Fact]
	public void Button_DoneButton_MatchesWinUIDesiredSize()
	{
		// WinUI reference (#961 repro, results/winui.txt): Button "Done" desired=58x32.
		Run(new Button { Text = "Done" }, native =>
		{
			var control = Assert.IsType<System.Windows.Controls.Button>(native);
			control.ApplyTemplate();
			control.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
			Assert.InRange(control.DesiredSize.Width, 54, 62);
			Assert.InRange(control.DesiredSize.Height, 31, 33);
		});
	}

	[Fact]
	public void Switch_IsLeftAlignedInItsSlot()
	{
		Run(new Switch(), native =>
		{
			Assert.Equal(System.Windows.HorizontalAlignment.Left, native.HorizontalAlignment);
			Assert.Equal(System.Windows.VerticalAlignment.Center, native.VerticalAlignment);
		});
	}

	[Fact]
	public void Picker_TitleIsHeaderAndBackgroundIsPainted()
	{
		var picker = new Picker
		{
			Title = "Kind",
			ItemsSource = new[] { "One", "Two" },
			BackgroundColor = Microsoft.Maui.Graphics.Colors.Navy,
			TextColor = Microsoft.Maui.Graphics.Colors.White,
		};
		Run(picker, native =>
		{
			var combo = Assert.IsType<System.Windows.Controls.ComboBox>(native);
			combo.ApplyTemplate();
			combo.Measure(new System.Windows.Size(300, double.PositiveInfinity));
			combo.Arrange(new System.Windows.Rect(combo.DesiredSize));
			combo.UpdateLayout();

			var header = (WTextBlock)combo.Template.FindName("Header", combo);
			Assert.Equal("Kind", header.Text);
			Assert.Equal(System.Windows.Visibility.Visible, header.Visibility);
			Assert.True(string.IsNullOrEmpty(combo.Text));
			Assert.InRange(combo.DesiredSize.Height, 57, 61);
			var chrome = (System.Windows.Controls.Border)combo.Template.FindName("Bd", combo);
			Assert.Equal(System.Windows.Media.Colors.Navy, Assert.IsType<WBrush>(chrome.Background).Color);

			picker.Title = null;
			combo.UpdateLayout();
			Assert.Equal(System.Windows.Visibility.Collapsed, header.Visibility);
			combo.Measure(new System.Windows.Size(300, double.PositiveInfinity));
			Assert.InRange(combo.DesiredSize.Height, 31, 33);
		});
	}

	[Fact]
	public void Prompt_FocusesAndSelectsEntryWhenShown()
	{
		StaHelper.RunOnSta(() =>
		{
			var dialog = WPFDialogService.CreatePromptDialog(null,
				new Microsoft.Maui.Controls.Internals.PromptArguments("Rename", "New name", initialValue: "Leaf"), _ => { });
			dialog.ShowActivated = false;
			dialog.Left = -10000;
			dialog.Show();
			try
			{
				System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
				var textBox = Assert.Single(Descendants(dialog).OfType<WTextBox>());
				Assert.Same(textBox, System.Windows.Input.FocusManager.GetFocusedElement(dialog));
				Assert.Equal("Leaf", textBox.SelectedText);
			}
			finally
			{
				dialog.Close();
			}
		});
	}

	[Fact]
	public void ActionSheet_LongTitleWraps()
	{
		StaHelper.RunOnSta(() =>
		{
			var title = string.Concat(Enumerable.Repeat("A very long action sheet title ", 6));
			var dialog = WPFDialogService.CreateActionSheetDialog(null,
				new Microsoft.Maui.Controls.Internals.ActionSheetArguments(title, "Cancel", null, ["One"]), _ => { });
			var heading = Assert.IsType<WTextBlock>(LogicalDescendants(dialog).OfType<WTextBlock>().First(t => t.Text == title));
			Assert.Equal(System.Windows.TextWrapping.Wrap, heading.TextWrapping);
			dialog.Close();
		});
	}

	static IEnumerable<object> LogicalDescendants(System.Windows.DependencyObject root)
	{
		foreach (var child in System.Windows.LogicalTreeHelper.GetChildren(root))
		{
			yield return child;
			if (child is System.Windows.DependencyObject d)
				foreach (var descendant in LogicalDescendants(d))
					yield return descendant;
		}
	}

	static IEnumerable<System.Windows.DependencyObject> Descendants(System.Windows.DependencyObject root)
	{
		for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
		{
			var child = VisualTreeHelper.GetChild(root, i);
			yield return child;
			foreach (var descendant in Descendants(child))
				yield return descendant;
		}
	}

	[Theory]
	[InlineData(AppTheme.Light, 26)]
	[InlineData(AppTheme.Dark, 255)]
	public void Picker_DefaultHeaderFollowsAppTheme(AppTheme theme, byte channel)
	{
		var previous = Application.Current;
		Application.Current = new Application { UserAppTheme = theme };
		try
		{
			Run(new Picker { Title = "Kind" }, native =>
			{
				var combo = Assert.IsType<System.Windows.Controls.ComboBox>(native);
				combo.ApplyTemplate();
				var header = (WTextBlock)combo.Template.FindName("Header", combo);
				Assert.Equal(System.Windows.Media.Color.FromRgb(channel, channel, channel), Assert.IsType<WBrush>(header.Foreground).Color);
				Assert.Equal(System.Windows.SystemColors.WindowColor, Assert.IsType<WBrush>(combo.Background).Color);
			});
		}
		finally
		{
			Application.Current = previous;
		}
	}

	[Fact]
	public void Picker_DefaultHeader_FollowsThemeChange_ButKeepsExplicitTitleColor()
	{
		var previous = Application.Current;
		var app = new Application { UserAppTheme = AppTheme.Light };
		Application.Current = app;
		Microsoft.Maui.Platforms.Windows.WPF.ThemeManager.ApplyThemeToApplication();
		try
		{
			var themed = new Picker { Title = "Kind" };
			var fixedColour = new Picker { Title = "Fixed", TitleColor = Microsoft.Maui.Graphics.Colors.Red };
			Run(new VerticalStackLayout { themed, fixedColour }, _ =>
			{
				WTextBlock HeaderOf(Picker picker)
				{
					var combo = Assert.IsType<System.Windows.Controls.ComboBox>(picker.Handler!.PlatformView);
					combo.ApplyTemplate();
					return (WTextBlock)combo.Template.FindName("Header", combo);
				}

				Assert.Equal(System.Windows.Media.Color.FromRgb(26, 26, 26), Assert.IsType<WBrush>(HeaderOf(themed).Foreground).Color);

				app.UserAppTheme = AppTheme.Dark;
				System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);

				Assert.Equal(System.Windows.Media.Colors.White, Assert.IsType<WBrush>(HeaderOf(themed).Foreground).Color);
				Assert.Equal(System.Windows.Media.Colors.Red, Assert.IsType<WBrush>(HeaderOf(fixedColour).Foreground).Color);
				themed.Handler?.DisconnectHandler();
				fixedColour.Handler?.DisconnectHandler();
			});
		}
		finally
		{
			Microsoft.Maui.Platforms.Windows.WPF.ThemeManager.Shutdown();
			Application.Current = previous;
		}
	}

	[Fact]
	public void Picker_ThemeUpdateQueuedBeforeDisconnect_DoesNotRunAgainstDetachedHandler()
	{
		var previous = Application.Current;
		var app = new Application { UserAppTheme = AppTheme.Light };
		Application.Current = app;
		Microsoft.Maui.Platforms.Windows.WPF.ThemeManager.ApplyThemeToApplication();
		try
		{
			var picker = new Picker { Title = "Kind" };
			Run(new VerticalStackLayout { picker }, _ =>
			{
				var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
				var queued = new List<System.Windows.Threading.DispatcherOperation>();
				System.Windows.Threading.DispatcherHookEventHandler onPosted = (_, e) => queued.Add(e.Operation);
				dispatcher.Hooks.OperationPosted += onPosted;
				try
				{
					app.UserAppTheme = AppTheme.Dark;
				}
				finally
				{
					dispatcher.Hooks.OperationPosted -= onPosted;
				}
				Assert.NotEmpty(queued);

				picker.Handler!.DisconnectHandler();
				dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);

				Assert.All(queued, operation =>
				{
					Assert.Equal(System.Windows.Threading.DispatcherOperationStatus.Completed, operation.Status);
					Assert.Null(operation.Task.Exception);
				});
			});
		}
		finally
		{
			Microsoft.Maui.Platforms.Windows.WPF.ThemeManager.Shutdown();
			Application.Current = previous;
		}
	}

	[Fact]
	public void SearchBar_LegacyAutomationName_ReachesEditableTextBox()
	{
		var search = new SearchBar();
#pragma warning disable CS0618
		Microsoft.Maui.Controls.AutomationProperties.SetName(search, "Legacy search");
#pragma warning restore CS0618
		Run(search, native =>
		{
			var textBox = Assert.Single(Descendants(native).OfType<WTextBox>());
			Assert.Equal("Legacy search", AutomationProperties.GetName(textBox));
			Assert.Equal("Legacy search", AutomationProperties.GetName(native));

#pragma warning disable CS0618
			Microsoft.Maui.Controls.AutomationProperties.SetName(search, "Renamed search");
			Microsoft.Maui.Controls.AutomationProperties.SetHelpText(search, "Legacy hint");
			Assert.Equal("Renamed search", AutomationProperties.GetName(textBox));
			Assert.Equal("Legacy hint", AutomationProperties.GetHelpText(textBox));

			search.ClearValue(Microsoft.Maui.Controls.AutomationProperties.NameProperty);
			search.ClearValue(Microsoft.Maui.Controls.AutomationProperties.HelpTextProperty);
#pragma warning restore CS0618
			Assert.Equal(string.Empty, AutomationProperties.GetName(textBox));
			Assert.Equal(string.Empty, AutomationProperties.GetHelpText(textBox));
		});
	}

	[Fact]
	public void Switch_ReservesWinUIFootprint()
	{
		Run(new Switch(), native =>
		{
			native.ApplyTemplate();
			native.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
			Assert.Equal(new System.Windows.Size(40, 40), native.DesiredSize);
			native.Arrange(new System.Windows.Rect(native.DesiredSize));
			var track = Assert.Single(Descendants(native).OfType<System.Windows.Controls.Border>());
			Assert.Equal(new System.Windows.Size(40, 20), track.RenderSize);
		});
	}

	[Fact]
	public void SearchBar_ReservesWinUIHeight()
	{
		// WinUI's search box is 32 high (TextControlThemeMinHeight); the bare WPF TextBox was 22.
		var search = new SearchBar { Placeholder = "Search", WidthRequest = 400 };
		Run(search, native =>
		{
			native.Measure(new System.Windows.Size(400, double.PositiveInfinity));
			Assert.Equal(32, native.DesiredSize.Height);
			native.Arrange(new System.Windows.Rect(native.DesiredSize));
			var textBox = Assert.Single(Descendants(native).OfType<WTextBox>());
			Assert.Equal(32, textBox.RenderSize.Height);
			Assert.Equal(System.Windows.VerticalAlignment.Center, textBox.VerticalContentAlignment);
		});
	}

	[Fact]
	public void Controls_InsideMauiContentView_ArrangeAtWinUIFootprints()
	{
		// Goes through ContentPanel and the MAUI layout pass (#968 changed how ContentPanel
		// measures children), not just the native controls on their own.
		var done = new Button { Text = "Done", HorizontalOptions = LayoutOptions.Start };
		var toggle = new Switch();
		var picker = new Picker { Title = "Pick one", ItemsSource = new[] { "A", "B" } };
		var root = new ContentView { Content = new VerticalStackLayout { Children = { done, toggle, picker } } };
		Run(root, native =>
		{
			native.Measure(new System.Windows.Size(320, double.PositiveInfinity));
			native.Arrange(new System.Windows.Rect(0, 0, 320, native.DesiredSize.Height));
			native.UpdateLayout();
			var button = (System.Windows.FrameworkElement)done.Handler!.PlatformView!;
			var sw = (System.Windows.FrameworkElement)toggle.Handler!.PlatformView!;
			var pk = (System.Windows.FrameworkElement)picker.Handler!.PlatformView!;
			Assert.InRange(button.RenderSize.Width, 54, 62);
			Assert.InRange(button.RenderSize.Height, 31, 33);
			Assert.Equal(new System.Windows.Size(40, 40), sw.RenderSize);
			Assert.InRange(pk.RenderSize.Height, 57, 61);
		});
	}

	static void Run(View view, Action<System.Windows.FrameworkElement> action)
	{
		StaHelper.RunOnSta(() =>
		{
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			using var app = MauiApp.CreateBuilder().UseMauiAppWPF<Application>().Build();
			try
			{
				var native = Assert.IsAssignableFrom<System.Windows.FrameworkElement>(
					view.ToPlatform(new WPFMauiContext(app.Services)));
				action(native);
			}
			finally
			{
				view.Handler?.DisconnectHandler();
			}
		});
	}
}
