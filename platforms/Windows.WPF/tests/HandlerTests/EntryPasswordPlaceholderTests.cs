using System.Windows.Documents;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Hosting.WPF;
using Microsoft.Maui.Dispatching;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platforms.Windows.WPF;
using Microsoft.Maui.WPF;
using WpfHandlers = Microsoft.Maui.Handlers.WPF;
using WPasswordBox = System.Windows.Controls.PasswordBox;
using WTextBox = System.Windows.Controls.TextBox;
using WWindow = System.Windows.Window;

namespace HandlerTests;

// Issue #961 row 11: the Entry placeholder must follow IsPassword onto the PasswordBox that replaces the TextBox.
[Collection("Window title")]
public class EntryPasswordPlaceholderTests
{
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void PasswordEntry_ShowsPlaceholderOverThePasswordBoxUntilTyped(bool initiallyPassword)
	{
		WpfApplicationHost.Run(_ =>
		{
			using var mauiApp = FontTests.CreateApp();
			var entry = new Entry { Placeholder = "Secret", IsPassword = initiallyPassword };
			var handler = new WpfHandlers.EntryHandler();
			handler.SetMauiContext(new WPFMauiContext(mauiApp.Services));
			handler.SetVirtualView(entry);
			var textBox = handler.PlatformView;
			var host = new System.Windows.Controls.StackPanel { Children = { textBox } };
			var nativeWindow = new WWindow { Content = host, Width = 400, Height = 300, ShowActivated = false };
			try
			{
				nativeWindow.Show();
				if (!initiallyPassword)
				{
					PumpUntil(() => VisiblePlaceholder(textBox) != null);
					Assert.NotNull(VisiblePlaceholder(textBox));
					entry.IsPassword = true;
				}
				var passwordBox = Assert.Single(Descendants(textBox).OfType<WPasswordBox>());
				PumpUntil(() => VisiblePlaceholder(passwordBox) != null);
				Assert.True(passwordBox.IsVisible);
				Assert.True(textBox.IsVisible);
				Assert.Null(AdornerOn(textBox));
				var hint = VisiblePlaceholder(passwordBox);
				Assert.NotNull(hint);
				Assert.Equal("Secret", hint!.Text);

				passwordBox.Password = "x";
				PumpUntil(() => VisiblePlaceholder(passwordBox) == null);
				Assert.Null(VisiblePlaceholder(passwordBox));
				Assert.Equal("x", entry.Text);

				passwordBox.Password = "";
				entry.IsPassword = false;
				PumpUntil(() => VisiblePlaceholder(textBox) != null);
				Assert.Null(AdornerOn(passwordBox));
				Assert.NotNull(VisiblePlaceholder(textBox));

				textBox.Text = "plain";
				Assert.Null(VisiblePlaceholder(textBox));
				textBox.Text = "";
				Assert.NotNull(VisiblePlaceholder(textBox));

				entry.IsPassword = true;
				PumpUntil(() => VisiblePlaceholder(passwordBox) != null);
				Assert.Same(passwordBox, Assert.Single(Descendants(textBox).OfType<WPasswordBox>()));
				Assert.NotNull(VisiblePlaceholder(passwordBox));
				Assert.Null(AdornerOn(textBox));
			}
			finally
			{
				nativeWindow.Close();
				((Microsoft.Maui.IElementHandler)handler).DisconnectHandler();
			}
		});
	}

	static IEnumerable<System.Windows.DependencyObject> Descendants(System.Windows.DependencyObject root)
	{
		for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
		{
			var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
			yield return child;
			foreach (var descendant in Descendants(child))
				yield return descendant;
		}
	}

	static WpfHandlers.PlaceholderAdorner? AdornerOn(System.Windows.UIElement element)
		=> AdornerLayer.GetAdornerLayer(element)?.GetAdorners(element)?.OfType<WpfHandlers.PlaceholderAdorner>().SingleOrDefault();

	static System.Windows.Controls.TextBlock? VisiblePlaceholder(System.Windows.UIElement element)
	{
		var adorner = AdornerOn(element);
		if (adorner is null || !adorner.IsVisible) return null;
		var block = (System.Windows.Controls.TextBlock)System.Windows.Media.VisualTreeHelper.GetChild(adorner, 0);
		return block.IsVisible ? block : null;
	}

	static void PumpUntil(Func<bool> condition)
	{
		var deadline = DateTime.UtcNow.AddSeconds(5);
		while (!condition() && DateTime.UtcNow < deadline)
		{
			var frame = new DispatcherFrame();
			System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, () => frame.Continue = false);
			System.Windows.Threading.Dispatcher.PushFrame(frame);
			Thread.Sleep(10);
		}
	}
}
