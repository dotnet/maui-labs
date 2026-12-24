using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Hosting.WPF;
using Microsoft.Maui.Handlers.WPF;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platform;
using Microsoft.Maui.Platforms.Windows.WPF;
using Microsoft.Maui.WPF;

namespace HandlerTests;

[Collection("WPF UI actions")]
public class FocusCommandRegressionTests
{
	[Fact]
	public void Unfocus_AfterFocusedCallbackMovesWithinOwner_ClearsLatestPart()
	{
		WpfApplicationHost.Run(_ =>
		{
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			using var app = MauiApp.CreateBuilder().UseMauiAppWPF<Application>().Build();
			var view = new SearchBar();
			var platform = (System.Windows.Controls.Grid)view.ToPlatform(new WPFMauiContext(app.Services));
			var text = Assert.IsType<System.Windows.Controls.TextBox>(platform.Children[0]);
			var button = Assert.IsType<System.Windows.Controls.Button>(platform.Children[2]);
			System.Windows.Input.FocusManager.SetIsFocusScope(text, true);
			System.Windows.Input.FocusManager.SetIsFocusScope(button, true);
			var window = new System.Windows.Window { Content = platform };
			try
			{
				view.Focused += (_, _) => System.Windows.Input.FocusManager.SetFocusedElement(button, button);
				System.Windows.Input.FocusManager.SetFocusedElement(text, text);
				Assert.True(view.IsFocused);
				Assert.Same(button, System.Windows.Input.FocusManager.GetFocusedElement(button));
				view.Unfocus();
				Assert.False(view.IsFocused);
				Assert.Null(System.Windows.Input.FocusManager.GetFocusedElement(button));
				// Both owned nested scopes are swept, not just the latest one.
				Assert.Null(System.Windows.Input.FocusManager.GetFocusedElement(text));
			}
			finally
			{
				window.Content = null;
				view.Handler?.DisconnectHandler();
			}
		});
	}

	[Fact]
	public void ClearFocused_AppSubscriberThrows_DoesNotBlockLaterFocused()
	{
		WpfApplicationHost.Run(_ =>
		{
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			using var app = MauiApp.CreateBuilder().UseMauiAppWPF<Application>().Build();
			var context = new WPFMauiContext(app.Services);
			var first = new Editor();
			var second = new Editor();
			var firstPlatform = (System.Windows.UIElement)first.ToPlatform(context);
			var secondPlatform = (System.Windows.UIElement)second.ToPlatform(context);
			var panel = new System.Windows.Controls.StackPanel();
			panel.Children.Add(firstPlatform);
			panel.Children.Add(secondPlatform);
			var window = new System.Windows.Window { Content = panel };
			try
			{
				System.Windows.Input.FocusManager.SetFocusedElement(window, firstPlatform);
				Assert.True(first.IsFocused);
				// Subscribed before the tracker's one-shot handler, so a throw skips that handler.
				first.PropertyChanged += (_, e) =>
				{
					if (e.PropertyName == nameof(VisualElement.IsFocused) && !first.IsFocused)
						throw new InvalidOperationException("app subscriber");
				};
				Assert.Throws<InvalidOperationException>(() => first.Handler!.DisconnectHandler());
				Assert.False(first.IsFocused);

				System.Windows.Input.FocusManager.SetFocusedElement(window, secondPlatform);
				Assert.True(second.IsFocused);
			}
			finally
			{
				window.Content = null;
				second.Handler?.DisconnectHandler();
			}
		});
	}

	[Fact]
	public void QueuedClearFromFocusedCallback_AppSubscriberThrows_DoesNotBlockLaterFocused()
	{
		WpfApplicationHost.Run(_ =>
		{
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			using var app = MauiApp.CreateBuilder().UseMauiAppWPF<Application>().Build();
			var context = new WPFMauiContext(app.Services);
			var a = new Editor();
			var b = new Editor();
			var c = new Editor();
			var panel = new System.Windows.Controls.StackPanel();
			var platforms = new System.Collections.Generic.List<System.Windows.UIElement>();
			var scopes = new System.Collections.Generic.List<System.Windows.DependencyObject>();
			foreach (var editor in new[] { a, b, c })
			{
				var scope = new System.Windows.Controls.StackPanel();
				System.Windows.Input.FocusManager.SetIsFocusScope(scope, true);
				var platform = (System.Windows.UIElement)editor.ToPlatform(context);
				scope.Children.Add(platform);
				panel.Children.Add(scope);
				platforms.Add(platform);
				scopes.Add(scope);
			}
			var window = new System.Windows.Window { Content = panel };
			try
			{
				var thrown = false;
				// Subscribed before the tracker's one-shot handler; the clear is queued (requested from A's
				// own Focused callback), so it throws later from the outer IsFocused=true write.
				a.PropertyChanged += (_, e) =>
				{
					if (e.PropertyName == nameof(VisualElement.IsFocused) && !a.IsFocused && !thrown)
					{
						thrown = true;
						throw new InvalidOperationException("app subscriber");
					}
				};
				a.Focused += (_, _) => System.Windows.Input.FocusManager.SetFocusedElement(scopes[1], platforms[1]);
				Assert.Throws<InvalidOperationException>(() => System.Windows.Input.FocusManager.SetFocusedElement(scopes[0], platforms[0]));
				Assert.True(thrown);
				Assert.False(a.IsFocused);

				System.Windows.Input.FocusManager.SetFocusedElement(scopes[2], platforms[2]);
				window.Dispatcher.Invoke(static () => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
				Assert.True(c.IsFocused);
				Assert.False(b.IsFocused);
			}
			finally
			{
				window.Content = null;
				foreach (var editor in new[] { a, b, c })
					editor.Handler?.DisconnectHandler();
			}
		});
	}

	[Fact]
	public void FocusedCallbackThrowsAfterRequestingTransfer_DoesNotBlockLaterFocused()
	{
		WpfApplicationHost.Run(_ =>
		{
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			using var app = MauiApp.CreateBuilder().UseMauiAppWPF<Application>().Build();
			var context = new WPFMauiContext(app.Services);
			var a = new Editor();
			var b = new Editor();
			var c = new Editor();
			var panel = new System.Windows.Controls.StackPanel();
			var platforms = new System.Collections.Generic.List<System.Windows.UIElement>();
			var scopes = new System.Collections.Generic.List<System.Windows.DependencyObject>();
			foreach (var editor in new[] { a, b, c })
			{
				var scope = new System.Windows.Controls.StackPanel();
				System.Windows.Input.FocusManager.SetIsFocusScope(scope, true);
				var platform = (System.Windows.UIElement)editor.ToPlatform(context);
				scope.Children.Add(platform);
				panel.Children.Add(scope);
				platforms.Add(platform);
				scopes.Add(scope);
			}
			var window = new System.Windows.Window { Content = panel };
			try
			{
				var thrown = false;
				// The transfer queues A's clear (and its barrier); the throw aborts A's setter before the
				// queued clear can apply. MAUI then leaves A's IsFocused setter marked as being set, so A keeps
				// reading focused (not recoverable by the tracker). This checks other views can still be focused,
				// not full recovery: focusing A again would leave its next clear queued forever.
				a.Focused += (_, _) =>
				{
					if (thrown)
						return;
					thrown = true;
					System.Windows.Input.FocusManager.SetFocusedElement(scopes[1], platforms[1]);
					throw new InvalidOperationException("app Focused handler");
				};
				Assert.Throws<InvalidOperationException>(() => System.Windows.Input.FocusManager.SetFocusedElement(scopes[0], platforms[0]));
				Assert.True(thrown);

				System.Windows.Input.FocusManager.SetFocusedElement(scopes[2], platforms[2]);
				window.Dispatcher.Invoke(static () => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
				Assert.True(c.IsFocused);
				Assert.False(b.IsFocused);
			}
			finally
			{
				window.Content = null;
				foreach (var editor in new[] { a, b, c })
					editor.Handler?.DisconnectHandler();
			}
		});
	}

	[Fact]
	public void Focus_PartRetainingLogicalFocusInOwnScopeInBackgroundWindow_ReportsFocused()
	{
		// A background (never activated) window has no keyboard focus, so Focus() leaves only logical
		// focus; it must succeed when the part still holds logical focus in its own scope.
		WpfApplicationHost.Run(_ =>
		{
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			using var app = MauiApp.CreateBuilder().UseMauiAppWPF<Application>().Build();
			var context = new WPFMauiContext(app.Services);
			var view = new SearchBar();
			var other = new Entry();
			var platform = (System.Windows.Controls.Grid)view.ToPlatform(context);
			var otherPlatform = (System.Windows.FrameworkElement)other.ToPlatform(context);
			var text = Assert.IsType<System.Windows.Controls.TextBox>(platform.Children[0]);
			System.Windows.Input.FocusManager.SetIsFocusScope(text, true);
			var panel = new System.Windows.Controls.StackPanel();
			panel.Children.Add(platform);
			panel.Children.Add(otherPlatform);
			var window = new System.Windows.Window { Content = panel, ShowActivated = false, ShowInTaskbar = false };
			try
			{
				window.Show();
				window.UpdateLayout();
				// A foreground-capable test host activates the window on the first Focus(), so reject
				// keyboard focus to keep it in the background state on every machine.
				window.PreviewGotKeyboardFocus += static (_, e) => e.Handled = true;
				Assert.False(window.IsKeyboardFocusWithin);
				System.Windows.Input.FocusManager.SetFocusedElement(text, text);
				Assert.True(view.IsFocused);
				Assert.True(other.Focus());
				Assert.False(view.IsFocused);
				Assert.False(window.IsKeyboardFocusWithin);
				// text keeps logical focus in its own scope, so focusing it again raises no GotFocus and
				// the SearchBar root's (window) scope points at the Entry.
				Assert.Same(text, System.Windows.Input.FocusManager.GetFocusedElement(text));

				var fr = view.Focus();
				Assert.True(fr);
				Assert.True(view.IsFocused);
				Assert.False(other.IsFocused);
			}
			finally
			{
				window.Content = null;
				window.Close();
				view.Handler?.DisconnectHandler();
				other.Handler?.DisconnectHandler();
			}
		});
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void Focus_FocusedCallbackMovesToViewInOtherScope_LeavesOneFocused(bool viaMauiFocus)
	{
		WpfApplicationHost.Run(_ =>
		{
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			using var app = MauiApp.CreateBuilder().UseMauiAppWPF<Application>().Build();
			var context = new WPFMauiContext(app.Services);
			var first = new Editor();
			var second = new Editor();
			var firstScope = new System.Windows.Controls.StackPanel();
			var secondScope = new System.Windows.Controls.StackPanel();
			System.Windows.Input.FocusManager.SetIsFocusScope(firstScope, true);
			System.Windows.Input.FocusManager.SetIsFocusScope(secondScope, true);
			var firstPlatform = (System.Windows.UIElement)first.ToPlatform(context);
			var secondPlatform = (System.Windows.UIElement)second.ToPlatform(context);
			firstScope.Children.Add(firstPlatform);
			secondScope.Children.Add(secondPlatform);
			var parent = new System.Windows.Controls.StackPanel();
			parent.Children.Add(firstScope);
			parent.Children.Add(secondScope);
			var window = new System.Windows.Window { Content = parent };
			try
			{
				var redirected = false;
				var events = new System.Collections.Generic.List<string>();
				first.Unfocused += (_, _) => events.Add("first-");
				second.Unfocused += (_, _) => events.Add("second-");
				second.Focused += (_, _) => events.Add(first.IsFocused ? "second+ (first still focused)" : "second+");
				var focusResult = (bool?)null;
				first.Focused += (_, _) =>
				{
					events.Add("first+");
					if (redirected)
						return;
					redirected = true;
					if (viaMauiFocus)
						focusResult = second.Focus();
					else
						System.Windows.Input.FocusManager.SetFocusedElement(secondScope, secondPlatform);
				};
				System.Windows.Input.FocusManager.SetFocusedElement(firstScope, firstPlatform);
				// Focused for the new view follows the queued Unfocused once the callback has returned.
				window.Dispatcher.Invoke(static () => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
				Assert.True(second.IsFocused);
				Assert.False(first.IsFocused);
				Assert.Equal(new[] { "first+", "first-", "second+" }, events);
				if (viaMauiFocus)
					Assert.True(focusResult);
			}
			finally
			{
				window.Content = null;
				first.Handler?.DisconnectHandler();
				second.Handler?.DisconnectHandler();
			}
		});
	}

	[Theory]
	[InlineData("third")]
	[InlineData("thirdRefocusesSecond")]
	[InlineData("secondTwice")]
	[InlineData("nestedPump")]
	[InlineData("disconnectFirst")]
	[InlineData("propertyChangedRedirect")]
	[InlineData("propertyChangedRedirectSync")]
	[InlineData("propertyChangedRedirectSameScope")]
	[InlineData("unfocusedRedirectSync")]
	public void Focus_FocusedCallbackMovesFocusTwice_WaitsForQueuedUnfocused(string mode)
	{
		WpfApplicationHost.Run(_ =>
		{
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			using var app = MauiApp.CreateBuilder().UseMauiAppWPF<Application>().Build();
			var context = new WPFMauiContext(app.Services);
			var views = new[] { new Editor(), new Editor(), new Editor() };
			var platforms = new System.Windows.UIElement[3];
			var scopes = new System.Windows.Controls.StackPanel[3];
			var parent = new System.Windows.Controls.StackPanel();
			for (int i = 0; i < 3; i++)
			{
				scopes[i] = new System.Windows.Controls.StackPanel();
				System.Windows.Input.FocusManager.SetIsFocusScope(scopes[i], true);
				platforms[i] = (System.Windows.UIElement)views[i].ToPlatform(context);
				parent.Children.Add(scopes[i]);
			}
			// In the same-scope mode the second view shares the first view's focus scope.
			var sameScope = mode == "propertyChangedRedirectSameScope";
			for (int i = 0; i < 3; i++)
				(sameScope && i == 1 ? scopes[0] : scopes[i]).Children.Add(platforms[i]);
			var window = new System.Windows.Window { Content = parent };
			try
			{
				var events = new System.Collections.Generic.List<string>();
				string Mark(int i, char sign)
				{
					var others = System.Linq.Enumerable.Count(views, v => v.IsFocused) - (sign == '+' ? 1 : 0);
					return $"{i}{sign}" + (others > 0 ? " (another still focused)" : "");
				}
				for (int i = 0; i < 3; i++)
				{
					var index = i;
					views[i].Unfocused += (_, _) => events.Add(Mark(index, '-'));
					views[i].Focused += (_, _) => events.Add(Mark(index, '+'));
				}
				var firstRedirected = false;
				var thirdRedirected = false;
				var focusResult = (bool?)null;
				views[0].Focused += (_, _) =>
				{
					if (firstRedirected || mode is "propertyChangedRedirectSync" or "propertyChangedRedirectSameScope" or "unfocusedRedirectSync")
						return;
					firstRedirected = true;
					System.Windows.Input.FocusManager.SetFocusedElement(scopes[1], platforms[1]);
					if (mode == "secondTwice")
					{
						focusResult = views[1].Focus();
					}
					else if (mode == "nestedPump")
					{
						// The queued Unfocused cannot apply until this callback returns; publication must not spin.
						window.Dispatcher.Invoke(static () => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
					}
					else if (mode is "third" or "thirdRefocusesSecond" or "disconnectFirst")
					{
						if (mode == "disconnectFirst")
							views[0].Handler?.DisconnectHandler();
						System.Windows.Input.FocusManager.SetFocusedElement(scopes[2], platforms[2]);
					}
				};
				var propertyRedirected = false;
				views[0].PropertyChanged += (_, e) =>
				{
					// PropertyChanged for IsFocused fires before Unfocused is raised.
					if (e.PropertyName != nameof(VisualElement.IsFocused) || views[0].IsFocused || propertyRedirected)
						return;
					propertyRedirected = true;
					if (mode is "propertyChangedRedirect" or "propertyChangedRedirectSync" or "propertyChangedRedirectSameScope")
						System.Windows.Input.FocusManager.SetFocusedElement(scopes[2], platforms[2]);
				};
				bool? thirdFocusedInUnfocused = null;
				views[0].Unfocused += (_, _) =>
				{
					if (mode != "unfocusedRedirectSync" || thirdFocusedInUnfocused != null)
						return;
					// Unfocused is already being raised, so this request must complete synchronously, like WinUI.
					System.Windows.Input.FocusManager.SetFocusedElement(scopes[2], platforms[2]);
					thirdFocusedInUnfocused = views[2].IsFocused;
				};
				views[2].Focused += (_, _) =>
				{
					if (mode != "thirdRefocusesSecond" || thirdRedirected)
						return;
					thirdRedirected = true;
					focusResult = views[1].Focus();
				};
				System.Windows.Input.FocusManager.SetFocusedElement(scopes[0], platforms[0]);
				window.Dispatcher.Invoke(static () => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
				if (mode is "propertyChangedRedirectSync" or "propertyChangedRedirectSameScope" or "unfocusedRedirectSync")
				{
					// The first view's IsFocused=false applies synchronously here, not from its own callback.
					System.Windows.Input.FocusManager.SetFocusedElement(sameScope ? scopes[0] : scopes[1], platforms[1]);
					window.Dispatcher.Invoke(static () => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
				}
				var secondWins = mode is not ("third" or "disconnectFirst" or "propertyChangedRedirect" or "propertyChangedRedirectSync" or "unfocusedRedirectSync");
				Assert.Equal(mode switch
				{
					"third" or "disconnectFirst" or "propertyChangedRedirect" or "propertyChangedRedirectSync" or "unfocusedRedirectSync" => new[] { "0+", "0-", "2+" },
					"thirdRefocusesSecond" => new[] { "0+", "0-", "2+", "2-", "1+" },
					_ => new[] { "0+", "0-", "1+" },
				}, events);
				if (mode is "secondTwice" or "thirdRefocusesSecond")
					Assert.True(focusResult);
				if (mode == "unfocusedRedirectSync")
					Assert.True(thirdFocusedInUnfocused);
				Assert.Equal(secondWins, views[1].IsFocused);
				Assert.Equal(!secondWins, views[2].IsFocused);
				Assert.False(views[0].IsFocused);
			}
			finally
			{
				window.Content = null;
				foreach (var view in views)
					view.Handler?.DisconnectHandler();
			}
		});
	}

	[Fact]
	public void Unfocus_NestedScopeCallbackRefocusesOtherPart_PreservesFocus()
	{
		WpfApplicationHost.Run(_ =>
		{
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			using var app = MauiApp.CreateBuilder().UseMauiAppWPF<Application>().Build();
			var view = new SearchBar();
			var platform = (System.Windows.Controls.Grid)view.ToPlatform(new WPFMauiContext(app.Services));
			var text = Assert.IsType<System.Windows.Controls.TextBox>(platform.Children[0]);
			var button = Assert.IsType<System.Windows.Controls.Button>(platform.Children[2]);
			System.Windows.Input.FocusManager.SetIsFocusScope(text, true);
			System.Windows.Input.FocusManager.SetIsFocusScope(button, true);
			var window = new System.Windows.Window { Content = platform };
			try
			{
				System.Windows.Input.FocusManager.SetFocusedElement(text, text);
				var redirected = false;
				view.Unfocused += (_, _) =>
				{
					if (redirected)
						return;
					redirected = true;
					System.Windows.Input.FocusManager.SetFocusedElement(button, button);
				};
				view.Unfocus();
				Assert.True(view.IsFocused);
				Assert.Same(button, System.Windows.Input.FocusManager.GetFocusedElement(button));
			}
			finally
			{
				window.Content = null;
				view.Handler?.DisconnectHandler();
			}
		});
	}

	[Fact]
	public void Unfocus_CompositeChildInNestedScope_ClearsLogicalFocus()
	{
		WpfApplicationHost.Run(_ =>
		{
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			using var app = MauiApp.CreateBuilder().UseMauiAppWPF<Application>().Build();
			var view = new SearchBar();
			var platform = (System.Windows.Controls.Grid)view.ToPlatform(new WPFMauiContext(app.Services));
			var text = Assert.IsType<System.Windows.Controls.TextBox>(platform.Children[0]);
			System.Windows.Input.FocusManager.SetIsFocusScope(text, true);
			var window = new System.Windows.Window { Content = platform };
			try
			{
				System.Windows.Input.FocusManager.SetFocusedElement(text, text);
				Assert.True(view.IsFocused);
				Assert.Same(text, System.Windows.Input.FocusManager.GetFocusedElement(text));
				view.Unfocus();
				Assert.False(view.IsFocused);
				Assert.Null(System.Windows.Input.FocusManager.GetFocusedElement(text));
			}
			finally
			{
				window.Content = null;
				view.Handler?.DisconnectHandler();
			}
		});
	}

	[Fact]
	public void Focus_NativeElementInDifferentScope_ClearsPreviousOwner()
	{
		WpfApplicationHost.Run(_ =>
		{
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			using var app = MauiApp.CreateBuilder().UseMauiAppWPF<Application>().Build();
			var view = new Editor();
			var firstScope = new System.Windows.Controls.StackPanel();
			var secondScope = new System.Windows.Controls.StackPanel();
			System.Windows.Input.FocusManager.SetIsFocusScope(firstScope, true);
			System.Windows.Input.FocusManager.SetIsFocusScope(secondScope, true);
			firstScope.Children.Add((System.Windows.UIElement)view.ToPlatform(new WPFMauiContext(app.Services)));
			var native = new System.Windows.Controls.TextBox();
			secondScope.Children.Add(native);
			var parent = new System.Windows.Controls.StackPanel();
			parent.Children.Add(firstScope);
			parent.Children.Add(secondScope);
			var window = new System.Windows.Window { Content = parent, ShowActivated = false, ShowInTaskbar = false };
			try
			{
				window.Show();
				window.UpdateLayout();
				Assert.True(view.Focus());
				native.Focus();
				Assert.False(view.IsFocused);
			}
			finally
			{
				window.Content = null;
				window.Close();
				view.Handler?.DisconnectHandler();
			}
		});
	}

	[Fact]
	public void Focus_RejectedKeyboardTransferToOtherScope_KeepsCurrentOwnerFocused()
	{
		WpfApplicationHost.Run(_ =>
		{
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			using var app = MauiApp.CreateBuilder().UseMauiAppWPF<Application>().Build();
			var context = new WPFMauiContext(app.Services);
			var first = new Editor();
			var second = new Editor();
			var firstScope = new System.Windows.Controls.StackPanel();
			var secondScope = new System.Windows.Controls.StackPanel();
			System.Windows.Input.FocusManager.SetIsFocusScope(firstScope, true);
			System.Windows.Input.FocusManager.SetIsFocusScope(secondScope, true);
			firstScope.Children.Add((System.Windows.UIElement)first.ToPlatform(context));
			var secondPlatform = (System.Windows.UIElement)second.ToPlatform(context);
			secondScope.Children.Add(secondPlatform);
			// Logical focus moves into the second scope, but the keyboard transfer is rejected.
			secondPlatform.PreviewGotKeyboardFocus += (_, e) => e.Handled = true;
			var parent = new System.Windows.Controls.StackPanel();
			parent.Children.Add(firstScope);
			parent.Children.Add(secondScope);
			var window = new System.Windows.Window { Content = parent, ShowActivated = false, ShowInTaskbar = false };
			try
			{
				window.Show();
				window.UpdateLayout();
				Assert.True(first.Focus());
				Assert.False(second.Focus());
				Assert.True(first.IsFocused);
				Assert.False(second.IsFocused);
			}
			finally
			{
				window.Content = null;
				window.Close();
				first.Handler?.DisconnectHandler();
				second.Handler?.DisconnectHandler();
			}
		});
	}

	[Fact]
	public void Focus_RejectedKeyboardTransferInSameScope_KeepsCurrentOwnerFocused()
	{
		WpfApplicationHost.Run(_ =>
		{
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			using var app = MauiApp.CreateBuilder().UseMauiAppWPF<Application>().Build();
			var first = new Editor();
			var second = new Editor();
			var layout = new VerticalStackLayout { first, second };
			var window = new System.Windows.Window
			{
				Content = layout.ToPlatform(new WPFMauiContext(app.Services)),
				ShowActivated = false,
				ShowInTaskbar = false,
			};
			var firstPlatform = (System.Windows.UIElement)first.Handler!.PlatformView!;
			var secondPlatform = (System.Windows.UIElement)second.Handler!.PlatformView!;
			var reject = true;
			System.Windows.Window? otherWindow = null;
			secondPlatform.PreviewGotKeyboardFocus += (_, e) => e.Handled = reject;
			try
			{
				window.Show();
				window.UpdateLayout();
				var other = new System.Windows.Controls.TextBox();
				otherWindow = new System.Windows.Window { Content = other, ShowActivated = false, ShowInTaskbar = false };
				otherWindow.Show();
				Assert.True(first.Focus());

				// FocusManager raises LostFocus on the first editor before the keyboard move is rejected.
				System.Windows.Input.FocusManager.SetFocusedElement(window, secondPlatform);
				Assert.True(first.IsFocused);
				window.Dispatcher.Invoke(static () => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
				Assert.Same(firstPlatform, System.Windows.Input.Keyboard.FocusedElement);
				Assert.True(first.IsFocused);
				Assert.False(second.IsFocused);

				// Keyboard focus later leaving the window is not evidence that the rejected move happened.
				System.Windows.Input.Keyboard.Focus(other);
				window.Dispatcher.Invoke(static () => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
				Assert.True(first.IsFocused);
				Assert.False(second.IsFocused);

				// Same, when focus leaves the window before the dispatcher drains. Restore native
				// keyboard focus on the first editor so this section rejects a fresh transfer.
				Assert.True(window.Activate(), "Native keyboard-focus tests require foreground access.");
				window.Dispatcher.Invoke(static () => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
				System.Windows.Input.Keyboard.Focus(firstPlatform);
				Assert.Same(firstPlatform, System.Windows.Input.Keyboard.FocusedElement);
				Assert.True(first.IsFocused);
				Assert.False(second.IsFocused);
				System.Windows.Input.FocusManager.SetFocusedElement(window, secondPlatform);
				System.Windows.Input.Keyboard.Focus(other);
				window.Dispatcher.Invoke(static () => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
				Assert.True(first.IsFocused);
				Assert.False(second.IsFocused);

				// An accepted transfer through the same path moves focus synchronously. The sections
				// above moved keyboard focus to the other window, so bring this window back first.
				reject = false;
				Assert.True(window.Activate(), "Native keyboard-focus tests require foreground access.");
				window.Dispatcher.Invoke(static () => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
				Assert.True(first.Focus());
				System.Windows.Input.FocusManager.SetFocusedElement(window, secondPlatform);
				Assert.Same(secondPlatform, System.Windows.Input.Keyboard.FocusedElement);
				Assert.False(first.IsFocused);
				Assert.True(second.IsFocused);

				// An accepted transfer followed by keyboard focus leaving the window before the
				// dispatcher drains still settles on the window's logical focus.
				Assert.True(first.Focus());
				window.Dispatcher.Invoke(static () => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
				System.Windows.Input.FocusManager.SetFocusedElement(window, secondPlatform);
				System.Windows.Input.Keyboard.Focus(other);
				window.Dispatcher.Invoke(static () => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
				Assert.Same(other, System.Windows.Input.Keyboard.FocusedElement);
				Assert.False(first.IsFocused);
				Assert.True(second.IsFocused);
			}
			finally
			{
				otherWindow?.Close();
				window.Content = null;
				window.Close();
				first.Handler?.DisconnectHandler();
				second.Handler?.DisconnectHandler();
				layout.Handler?.DisconnectHandler();
			}
		});
	}

	[Fact]
	public void Focus_KeyboardReturnsToNativeElementInOwnScope_ClearsPreviousOwner()
	{
		WpfApplicationHost.Run(_ =>
		{
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			using var app = MauiApp.CreateBuilder().UseMauiAppWPF<Application>().Build();
			var editor = new Editor();
			var native = new System.Windows.Controls.TextBox();
			var nativeScope = new System.Windows.Controls.StackPanel();
			System.Windows.Input.FocusManager.SetIsFocusScope(nativeScope, true);
			nativeScope.Children.Add(native);
			var panel = new System.Windows.Controls.StackPanel();
			panel.Children.Add(nativeScope);
			panel.Children.Add((System.Windows.UIElement)editor.ToPlatform(new WPFMauiContext(app.Services)));
			var window = new System.Windows.Window { Content = panel, ShowActivated = false, ShowInTaskbar = false };
			try
			{
				window.Show();
				window.UpdateLayout();
				Assert.True(native.Focus());
				Assert.True(editor.Focus());
				Assert.True(editor.IsFocused);

				// The native scope still remembers the TextBox, so this raises no GotFocus/LostFocus.
				Assert.True(native.Focus());
				window.Dispatcher.Invoke(static () => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
				Assert.Same(native, System.Windows.Input.Keyboard.FocusedElement);
				Assert.False(editor.IsFocused);
			}
			finally
			{
				window.Content = null;
				window.Close();
				editor.Handler?.DisconnectHandler();
			}
		});
	}

	[Fact]
	public void Focus_AcceptedTransferFromNativeElementThenDeactivation_KeepsFocused()
	{
		WpfApplicationHost.Run(_ =>
		{
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			using var app = MauiApp.CreateBuilder().UseMauiAppWPF<Application>().Build();
			var editor = new Editor();
			var native = new System.Windows.Controls.TextBox();
			var editorPlatform = (System.Windows.UIElement)editor.ToPlatform(new WPFMauiContext(app.Services));
			var panel = new System.Windows.Controls.StackPanel();
			panel.Children.Add(native);
			panel.Children.Add(editorPlatform);
			var window = new System.Windows.Window { Content = panel, ShowActivated = false, ShowInTaskbar = false };
			System.Windows.Window? otherWindow = null;
			try
			{
				window.Show();
				window.UpdateLayout();
				var other = new System.Windows.Controls.TextBox();
				otherWindow = new System.Windows.Window { Content = other, ShowActivated = false, ShowInTaskbar = false };
				otherWindow.Show();
				Assert.True(native.Focus());
				window.Dispatcher.Invoke(static () => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);

				// The native control still holds the keyboard when GotFocus reaches the editor; the
				// accepted keyboard move must settle before focus leaves the window.
				System.Windows.Input.FocusManager.SetFocusedElement(window, editorPlatform);
				Assert.Same(editorPlatform, System.Windows.Input.Keyboard.FocusedElement);
				System.Windows.Input.Keyboard.Focus(other);
				window.Dispatcher.Invoke(static () => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
				Assert.True(editor.IsFocused);
			}
			finally
			{
				otherWindow?.Close();
				window.Content = null;
				window.Close();
				editor.Handler?.DisconnectHandler();
			}
		});
	}

	[Fact]
	public void Unfocus_PartInOwnFocusScope_ClearsNestedLogicalFocus()
	{
		WpfApplicationHost.Run(_ =>
		{
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			using var app = MauiApp.CreateBuilder().UseMauiAppWPF<Application>().Build();
			var searchBar = new SearchBar();
			var layout = new VerticalStackLayout { searchBar };
			var window = new System.Windows.Window
			{
				Content = layout.ToPlatform(new WPFMauiContext(app.Services)),
				ShowActivated = false,
				ShowInTaskbar = false,
			};
			try
			{
				window.Show();
				window.UpdateLayout();
				var inner = Assert.Single(FindDescendants<System.Windows.Controls.TextBox>((System.Windows.DependencyObject)searchBar.Handler!.PlatformView!));
				System.Windows.Input.FocusManager.SetIsFocusScope(inner, true);
				Assert.True(searchBar.Focus());
				Assert.True(inner.IsKeyboardFocused);

				searchBar.Unfocus();
				window.Dispatcher.Invoke(static () => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
				Assert.False(searchBar.IsFocused);
				Assert.False(inner.IsKeyboardFocused);
				Assert.Null(System.Windows.Input.FocusManager.GetFocusedElement(System.Windows.Input.FocusManager.GetFocusScope(inner)));

				Assert.True(searchBar.Focus());
				Assert.True(searchBar.IsFocused);
			}
			finally
			{
				window.Content = null;
				window.Close();
				searchBar.Handler?.DisconnectHandler();
				layout.Handler?.DisconnectHandler();
			}
		});
	}

	[Fact]
	public void Focus_NestedScopesWithRedirect_OnlyFinalOwnerIsFocused()
	{
		WpfApplicationHost.Run(_ =>
		{
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			using var app = MauiApp.CreateBuilder().UseMauiAppWPF<Application>().Build();
			var context = new WPFMauiContext(app.Services);
			var first = new Editor();
			var second = new Editor();
			var third = new Editor();
			var views = new[] { first, second, third };
			var parent = new System.Windows.Controls.StackPanel();
			foreach (var view in views)
			{
				var scope = new System.Windows.Controls.StackPanel();
				System.Windows.Input.FocusManager.SetIsFocusScope(scope, true);
				scope.Children.Add((System.Windows.UIElement)view.ToPlatform(context));
				parent.Children.Add(scope);
			}
			var window = new System.Windows.Window { Content = parent, ShowActivated = false, ShowInTaskbar = false };
			var redirect = false;
			first.Unfocused += (_, _) => { if (redirect) third.Focus(); };
			try
			{
				window.Show();
				window.UpdateLayout();
				Assert.True(first.Focus());
				redirect = true;
				Assert.False(second.Focus());
				Assert.False(first.IsFocused);
				Assert.False(second.IsFocused);
				Assert.True(third.IsFocused);
			}
			finally
			{
				redirect = false;
				window.Content = null;
				window.Close();
				foreach (var view in views)
					view.Handler?.DisconnectHandler();
			}
		});
	}

	[Fact]
	public void Focus_EditorsInDifferentScopes_OnlyLatestEditorIsFocused()
	{
		WpfApplicationHost.Run(_ =>
		{
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			using var app = MauiApp.CreateBuilder().UseMauiAppWPF<Application>().Build();
			var context = new WPFMauiContext(app.Services);
			var first = new Editor();
			var second = new Editor();
			var firstScope = new System.Windows.Controls.StackPanel();
			var secondScope = new System.Windows.Controls.StackPanel();
			System.Windows.Input.FocusManager.SetIsFocusScope(firstScope, true);
			System.Windows.Input.FocusManager.SetIsFocusScope(secondScope, true);
			firstScope.Children.Add((System.Windows.UIElement)first.ToPlatform(context));
			secondScope.Children.Add((System.Windows.UIElement)second.ToPlatform(context));
			var parent = new System.Windows.Controls.StackPanel();
			parent.Children.Add(firstScope);
			parent.Children.Add(secondScope);
			var window = new System.Windows.Window { Content = parent, ShowActivated = false, ShowInTaskbar = false };
			try
			{
				window.Show();
				window.UpdateLayout();
				Assert.True(first.Focus());
				Assert.True(first.IsFocused);
				Assert.True(second.Focus());
				Assert.False(first.IsFocused);
				Assert.True(second.IsFocused);
			}
			finally
			{
				window.Content = null;
				window.Close();
				first.Handler?.DisconnectHandler();
				second.Handler?.DisconnectHandler();
			}
		});
	}

	[Fact]
	public void Focus_DetachedEditor_ReturnsFalseWithoutSettingFocus()
	{
		WpfApplicationHost.Run(_ =>
		{
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			using var app = MauiApp.CreateBuilder().UseMauiAppWPF<Application>().Build();
			var editor = new Editor();
			editor.ToPlatform(new WPFMauiContext(app.Services));
			try
			{
				Assert.False(editor.Focus());
				Assert.False(editor.IsFocused);
			}
			finally
			{
				editor.Handler?.DisconnectHandler();
			}
		});
	}

	[Fact]
	public void Focus_DisconnectedChild_DoesNotFocusAncestor()
	{
		WpfApplicationHost.Run(_ =>
		{
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			using var app = MauiApp.CreateBuilder().UseMauiAppWPF<Application>().Build();
			var editor = new Editor();
			var layout = new VerticalStackLayout { editor };
			var nativeLayout = (System.Windows.UIElement)layout.ToPlatform(new WPFMauiContext(app.Services));
			var native = (System.Windows.IInputElement)editor.Handler!.PlatformView!;
			var other = new System.Windows.Controls.TextBox();
			var parent = new System.Windows.Controls.StackPanel();
			parent.Children.Add(nativeLayout);
			parent.Children.Add(other);
			var window = new System.Windows.Window { Content = parent };
			try
			{
				System.Windows.Input.FocusManager.SetFocusedElement(window, native);
				editor.Handler.DisconnectHandler();
				System.Windows.Input.FocusManager.SetFocusedElement(window, other);
				System.Windows.Input.FocusManager.SetFocusedElement(window, native);
				Assert.False(layout.IsFocused);
			}
			finally
			{
				window.Content = null;
				layout.Handler?.DisconnectHandler();
			}
		});
	}

	[Fact]
	public void PasswordEntry_Toggle_RestoresAppTemplateAndToleratesExternalTemplateSwap()
	{
		WpfApplicationHost.Run(_ =>
		{
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			using var app = MauiApp.CreateBuilder().UseMauiAppWPF<Application>().Build();
			var entry = new Entry { Text = "abc" };
			var handler = new EntryHandler();
			handler.SetMauiContext(new WPFMauiContext(app.Services));
			handler.SetVirtualView(entry);
			var platform = (System.Windows.Controls.TextBox)handler.PlatformView;
			try
			{
				// An app-provided local Template survives a password round trip.
				var appTemplate = new System.Windows.Controls.ControlTemplate(typeof(System.Windows.Controls.TextBox));
				platform.Template = appTemplate;
				entry.IsPassword = true;
				Assert.NotSame(appTemplate, platform.Template);
				entry.IsPassword = false;
				Assert.Same(appTemplate, platform.Template);
				Assert.Equal("abc", platform.Text);

				// If the template is replaced while hosting, leaving password mode must not throw.
				entry.IsPassword = true;
				platform.Template = new System.Windows.Controls.ControlTemplate(typeof(System.Windows.Controls.TextBox));
				platform.ApplyTemplate();
				entry.IsPassword = false;
				Assert.Equal("abc", platform.Text);

				// Same, with the replacement template set but not applied yet.
				entry.IsPassword = true;
				platform.Template = new System.Windows.Controls.ControlTemplate(typeof(System.Windows.Controls.TextBox));
				entry.IsPassword = false;
				Assert.Equal("abc", platform.Text);

				// A bound Focusable survives repeated round trips.
				var source = new System.Windows.Controls.CheckBox { IsChecked = true };
				System.Windows.Data.BindingOperations.SetBinding(platform, System.Windows.UIElement.FocusableProperty,
					new System.Windows.Data.Binding(nameof(System.Windows.Controls.CheckBox.IsChecked)) { Source = source });
				for (int i = 0; i < 2; i++)
				{
					entry.IsPassword = true;
					entry.IsPassword = false;
				}
				source.IsChecked = false;
				Assert.False(platform.Focusable);
				Assert.NotNull(System.Windows.Data.BindingOperations.GetBinding(platform, System.Windows.UIElement.FocusableProperty));

				// Dynamic-resource references keep tracking their resources after round trips.
				var resourceTemplate = new System.Windows.Controls.ControlTemplate(typeof(System.Windows.Controls.TextBox));
				platform.Resources["AppTabStop"] = true;
				platform.Resources["AppTemplate"] = resourceTemplate;
				platform.SetResourceReference(System.Windows.Controls.Control.IsTabStopProperty, "AppTabStop");
				platform.SetResourceReference(System.Windows.Controls.Control.TemplateProperty, "AppTemplate");
				for (int i = 0; i < 2; i++)
				{
					entry.IsPassword = true;
					Assert.False(platform.IsTabStop);
					entry.IsPassword = false;
					Assert.True(platform.IsTabStop);
					Assert.Same(resourceTemplate, platform.Template);
				}
				var updatedTemplate = new System.Windows.Controls.ControlTemplate(typeof(System.Windows.Controls.TextBox));
				platform.Resources["AppTabStop"] = false;
				platform.Resources["AppTemplate"] = updatedTemplate;
				Assert.False(platform.IsTabStop);
				Assert.Same(updatedTemplate, platform.Template);

				// A read-only password Entry rejects user edits.
				entry.IsReadOnly = true;
				entry.IsPassword = true;
				platform.ApplyTemplate();
				var password = Assert.Single(FindDescendants<System.Windows.Controls.PasswordBox>(platform));
				password.Password = "changed";
				Assert.Equal("abc", entry.Text);
				Assert.Equal("abc", password.Password);
			}
			finally
			{
				((IElementHandler)handler).DisconnectHandler();
			}
		});
	}

	[Fact]
	public void PasswordEntry_ToPlatform_HostsPasswordBoxInPlatformView()
	{
		WpfApplicationHost.Run(_ =>
		{
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			using var app = MauiApp.CreateBuilder().UseMauiAppWPF<Application>().Build();
			var entry = new Entry { IsPassword = true, Text = "abc" };
			var layout = new VerticalStackLayout { entry };
			var root = (System.Windows.FrameworkElement)layout.ToPlatform(new WPFMauiContext(app.Services));
			try
			{
				// A handler failure is swallowed by LayoutHandler and replaced with a placeholder.
				var platform = Assert.IsType<System.Windows.Controls.TextBox>(entry.Handler?.PlatformView);
				root.Measure(new System.Windows.Size(300, 300));
				root.Arrange(new System.Windows.Rect(0, 0, 300, 300));
				var password = Assert.Single(FindDescendants<System.Windows.Controls.PasswordBox>(platform));
				Assert.Equal("abc", password.Password);
				Assert.True(password.ActualWidth > 0 && password.ActualHeight > 0);
				// The hidden TextBox (and its automation peer) must not carry the plain text.
				Assert.Equal(string.Empty, platform.Text);
				Assert.Equal(string.Empty, ((System.Windows.Automation.Provider.IValueProvider)System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(platform).GetPattern(System.Windows.Automation.Peers.PatternInterface.Value)).Value);

				// Text typed into the PasswordBox survives switching password mode off.
				password.Password = "abcx";
				Assert.Equal("abcx", entry.Text);

				entry.IsPassword = false;
				Assert.Empty(FindDescendants<System.Windows.Controls.PasswordBox>(platform));
				Assert.Equal("abcx", platform.Text);
				Assert.True(platform.Focusable);
				entry.Text = "abcd";
				entry.IsPassword = true;
				platform.UpdateLayout(); root.Measure(new System.Windows.Size(300, 300)); root.Arrange(new System.Windows.Rect(0, 0, 300, 300));
				password = Assert.Single(FindDescendants<System.Windows.Controls.PasswordBox>(platform));
				Assert.Equal("abcd", password.Password);
				Assert.False(platform.Focusable);

				// A style template must not override the hosting template while in password mode.
				var style = new System.Windows.Style(typeof(System.Windows.Controls.TextBox));
				style.Setters.Add(new System.Windows.Setter(System.Windows.Controls.Control.TemplateProperty, new System.Windows.Controls.ControlTemplate(typeof(System.Windows.Controls.TextBox))));
				platform.Style = style;
				root.Measure(new System.Windows.Size(301, 300)); root.Arrange(new System.Windows.Rect(0, 0, 301, 300));
				Assert.Same(password, Assert.Single(FindDescendants<System.Windows.Controls.PasswordBox>(platform)));

				// Reconnecting the same Entry to a new handler builds a fresh PasswordBox and leaves
				// the old platform view in plain TextBox mode.
				var oldHandler = entry.Handler!;
				oldHandler.DisconnectHandler();
				Assert.Empty(FindDescendants<System.Windows.Controls.PasswordBox>(platform));
				Assert.True(platform.Focusable);
				// Teardown is not leaving password mode: the retired TextBox must not expose the password.
				Assert.Equal(string.Empty, platform.Text);
				entry.Handler = null;
				var reconnected = Assert.IsType<System.Windows.Controls.TextBox>(entry.ToPlatform(new WPFMauiContext(app.Services)));
				Assert.NotSame(platform, reconnected);
				reconnected.Measure(new System.Windows.Size(300, 300)); reconnected.Arrange(new System.Windows.Rect(0, 0, 300, 300));
				var fresh = Assert.Single(FindDescendants<System.Windows.Controls.PasswordBox>(reconnected));
				Assert.NotSame(password, fresh);
				Assert.Equal("abcd", fresh.Password);
			}
			finally
			{
				entry.Handler?.DisconnectHandler();
				layout.Handler?.DisconnectHandler();
			}
		});
	}

	[Fact]
	public void PasswordEntry_ToggleWhileFocused_KeepsFocusTextAndSingleCompleted()
	{
		WpfApplicationHost.Run(_ =>
		{
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			using var app = MauiApp.CreateBuilder().UseMauiAppWPF<Application>().Build();
			var entry = new Entry { IsPassword = true };
			var layout = new VerticalStackLayout { entry };
			var window = new System.Windows.Window
			{
				Content = layout.ToPlatform(new WPFMauiContext(app.Services)),
				ShowActivated = false,
				ShowInTaskbar = false,
			};
			var unfocused = 0;
			var completed = 0;
			entry.Unfocused += (_, _) => unfocused++;
			entry.Completed += (_, _) => completed++;
			try
			{
				window.Show();
				window.UpdateLayout();
				Assert.True(entry.Focus());
				var platform = (System.Windows.Controls.TextBox)entry.Handler!.PlatformView!;
				var password = Assert.IsType<System.Windows.Controls.PasswordBox>(System.Windows.Input.Keyboard.FocusedElement);
				System.Windows.Input.TextCompositionManager.StartComposition(
					new System.Windows.Input.TextComposition(System.Windows.Input.InputManager.Current, password, "abc"));
				Assert.Equal("abc", entry.Text);

				// Enter bubbles from the PasswordBox through the hosting TextBox: Completed once.
				var source = System.Windows.PresentationSource.FromVisual(password)!;
				password.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, source, 0, System.Windows.Input.Key.Enter)
				{
					RoutedEvent = System.Windows.UIElement.KeyUpEvent,
				});
				Assert.Equal(1, completed);

				entry.IsPassword = false;
				window.UpdateLayout();
				window.Dispatcher.Invoke(static () => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
				Assert.Same(platform, System.Windows.Input.Keyboard.FocusedElement);
				Assert.Equal("abc", platform.Text);
				Assert.True(entry.IsFocused);
				System.Windows.Input.TextCompositionManager.StartComposition(
					new System.Windows.Input.TextComposition(System.Windows.Input.InputManager.Current, platform, "d"));
				Assert.Equal("abcd", entry.Text);

				entry.IsPassword = true;
				window.UpdateLayout();
				window.Dispatcher.Invoke(static () => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
				password = Assert.IsType<System.Windows.Controls.PasswordBox>(System.Windows.Input.Keyboard.FocusedElement);
				Assert.Equal("abcd", password.Password);
				Assert.Equal(string.Empty, platform.Text);
				Assert.True(password.ActualWidth > 0);
				Assert.True(entry.IsFocused);
				Assert.Equal(0, unfocused);
			}
			finally
			{
				window.Content = null;
				window.Close();
				entry.Handler?.DisconnectHandler();
				layout.Handler?.DisconnectHandler();
			}
		});
	}

	[Fact]
	public void Focus_InitiallyPasswordEntry_AttachesAndFocusesPasswordBox()
	{
		WpfApplicationHost.Run(_ =>
		{
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			using var app = MauiApp.CreateBuilder().UseMauiAppWPF<Application>().Build();
			var entry = new Entry { IsPassword = true };
			var layout = new VerticalStackLayout { entry };
			var window = new System.Windows.Window
			{
				Content = layout.ToPlatform(new WPFMauiContext(app.Services)),
				ShowActivated = false,
				ShowInTaskbar = false,
			};
			try
			{
				window.Show();
				window.UpdateLayout();
				window.Dispatcher.Invoke(static () => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
				Assert.True(entry.Focus());
				var focused = System.Windows.Input.FocusManager.GetFocusedElement(window);
				var password = Assert.IsType<System.Windows.Controls.PasswordBox>(focused);
				Assert.True(password.ActualWidth > 0 && password.ActualHeight > 0, "The password box must be laid out and visible.");
				Assert.True(password.IsVisible);
				Assert.True(entry.IsFocused);

				// The visible surface of the Entry must be the password box, so clicks reach it.
				var platform = (System.Windows.FrameworkElement)entry.Handler!.PlatformView!;
				var hit = platform.InputHitTest(new System.Windows.Point(platform.ActualWidth / 2, platform.ActualHeight / 2)) as System.Windows.DependencyObject;
				Assert.Contains(password, Ancestors(hit));

				// Typing into the password box reaches Entry.Text.
				System.Windows.Input.TextCompositionManager.StartComposition(
					new System.Windows.Input.TextComposition(System.Windows.Input.InputManager.Current, password, "s3cret"));
				Assert.Equal("s3cret", password.Password);
				Assert.Equal("s3cret", entry.Text);
			}
			finally
			{
				window.Content = null;
				window.Close();
				entry.Handler?.DisconnectHandler();
				layout.Handler?.DisconnectHandler();
			}
		});
	}

	[Fact]
	public void Focus_PasswordEntryInBackgroundWindow_FocusesPasswordBox()
	{
		WpfApplicationHost.Run(_ =>
		{
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			using var app = MauiApp.CreateBuilder().UseMauiAppWPF<Application>().Build();
			var entry = new Entry { IsPassword = true };
			var handler = new EntryHandler();
			handler.SetMauiContext(new WPFMauiContext(app.Services));
			handler.SetVirtualView(entry);
			var panel = new System.Windows.Controls.StackPanel();
			panel.Children.Add(handler.PlatformView);
			var other = new System.Windows.Controls.TextBox();
			panel.Children.Add(other);
			handler.UpdateValue(nameof(IEntry.IsPassword));
			var window = new System.Windows.Window
			{
				Content = panel,
				ShowActivated = false,
				ShowInTaskbar = false,
			};
			var focused = 0;
			var unfocused = 0;
			entry.Focused += (_, _) => focused++;
			entry.Unfocused += (_, _) => unfocused++;
			try
			{
				window.Show();
				window.UpdateLayout();
				// Switching to password mode must not add children next to the Entry.
				Assert.Equal(2, panel.Children.Count);
				var password = Assert.Single(FindDescendants<System.Windows.Controls.PasswordBox>(handler.PlatformView));
				Assert.True(password.ActualWidth > 0);
				System.Windows.Input.FocusManager.SetFocusedElement(window, other);

				Assert.True(entry.Focus());
				Assert.Same(password, System.Windows.Input.FocusManager.GetFocusedElement(window));
				Assert.True(entry.IsFocused);
				Assert.Equal(1, focused);

				System.Windows.Input.FocusManager.SetFocusedElement(window, other);
				Assert.False(entry.IsFocused);
				Assert.Equal(1, unfocused);
			}
			finally
			{
				window.Content = null;
				window.Close();
				((IElementHandler)handler).DisconnectHandler();
			}
		});
	}

	[Fact]
	public void Focus_NativeLogicalFocusOnInputControls_RaisesPairedEvents()
	{
		WpfApplicationHost.Run(_ =>
		{
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			using var app = MauiApp.CreateBuilder().UseMauiAppWPF<Application>().Build();
			var context = new WPFMauiContext(app.Services);
			View[] views =
			[
				new Entry(), new Editor(), new SearchBar(), new Picker(), new DatePicker(),
				new CheckBox(), new Switch(), new Button(), new Slider(),
			];
			var layout = new VerticalStackLayout();
			foreach (var view in views)
				layout.Add(view);
			var window = new System.Windows.Window { Content = layout.ToPlatform(context) };
			var events = new List<string>();
			foreach (var view in views)
			{
				var name = view.GetType().Name;
				view.Focused += (_, _) => events.Add(name + ".Focused");
				view.Unfocused += (_, _) => events.Add(name + ".Unfocused");
			}
			try
			{
				View? previous = null;
				foreach (var view in views)
				{
					var target = view.Handler!.PlatformView switch
					{
						System.Windows.Controls.Grid grid when view is SearchBar => (System.Windows.IInputElement)grid.Children[0],
						System.Windows.Controls.DatePicker picker => DatePickerTextBox(picker),
						System.Windows.IInputElement element => element,
						_ => throw new InvalidOperationException("The view has no native focus target."),
					};
					events.Clear();
					System.Windows.Input.FocusManager.SetFocusedElement(window, target);
					Assert.True(view.IsFocused, $"{view.GetType().Name}.IsFocused was false");
					var expected = previous == null
						? new[] { view.GetType().Name + ".Focused" }
						: new[] { previous.GetType().Name + ".Unfocused", view.GetType().Name + ".Focused" };
					Assert.Equal(expected, events);
					previous = view;
				}
			}
			finally
			{
				window.Content = null;
				foreach (var view in views)
					view.Handler?.DisconnectHandler();
				layout.Handler?.DisconnectHandler();
			}
		});
	}

	static System.Windows.IInputElement DatePickerTextBox(System.Windows.Controls.DatePicker picker)
	{
		picker.ApplyTemplate();
		return Assert.IsAssignableFrom<System.Windows.IInputElement>(picker.Template.FindName("PART_TextBox", picker));
	}

	[Fact]
	public void Focus_InputControlsInBackgroundWindow_ReturnsTrueAndRaisesEvents()
	{
		WpfApplicationHost.Run(_ =>
		{
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			using var app = MauiApp.CreateBuilder().UseMauiAppWPF<Application>().Build();
			var context = new WPFMauiContext(app.Services);
			View[] views =
			[
				new Entry(), new Editor(), new SearchBar(), new Picker(), new DatePicker(),
				new CheckBox(), new Switch(), new Button(), new Slider(),
			];
			var layout = new VerticalStackLayout();
			foreach (var view in views)
				layout.Add(view);
			var other = new System.Windows.Controls.TextBox();
			var panel = new System.Windows.Controls.StackPanel();
			panel.Children.Add((System.Windows.UIElement)layout.ToPlatform(context));
			panel.Children.Add(other);
			var window = new System.Windows.Window
			{
				Content = panel,
				Height = 700,
				Width = 400,
				ShowActivated = false,
				ShowInTaskbar = false,
			};
			var events = new List<string>();
			foreach (var view in views)
			{
				var name = view.GetType().Name;
				view.Focused += (_, _) => events.Add(name + ".Focused");
				view.Unfocused += (_, _) => events.Add(name + ".Unfocused");
			}
			try
			{
				window.Show();
				window.UpdateLayout();
				window.Dispatcher.Invoke(static () => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
				System.Windows.Input.FocusManager.SetFocusedElement(window, other);

				View? previous = null;
				foreach (var view in views)
				{
					events.Clear();
					Assert.True(view.Focus(), $"{view.GetType().Name}.Focus() returned false");
					Assert.True(view.IsFocused, $"{view.GetType().Name}.IsFocused was false");
					var expected = previous == null
						? new[] { view.GetType().Name + ".Focused" }
						: new[] { previous.GetType().Name + ".Unfocused", view.GetType().Name + ".Focused" };
					Assert.Equal(expected, events);
					previous = view;
				}
			}
			finally
			{
				window.Content = null;
				window.Close();
				foreach (var view in views)
					view.Handler?.DisconnectHandler();
				layout.Handler?.DisconnectHandler();
			}
		});
	}

	[Fact]
	public void Unfocus_UnfocusedHandlerMovesFocus_PreservesNewOwner()
	{
		WpfApplicationHost.Run(_ =>
		{
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			using var app = MauiApp.CreateBuilder().UseMauiAppWPF<Application>().Build();
			var context = new WPFMauiContext(app.Services);
			var first = new Editor();
			var second = new Editor();
			var firstNative = (System.Windows.UIElement)first.ToPlatform(context);
			var secondNative = (System.Windows.UIElement)second.ToPlatform(context);
			var panel = new System.Windows.Controls.StackPanel();
			panel.Children.Add(firstNative);
			panel.Children.Add(secondNative);
			var window = new System.Windows.Window { Content = panel };
			var redirect = false;
			first.Unfocused += (_, _) =>
			{
				if (redirect)
					System.Windows.Input.FocusManager.SetFocusedElement(window, secondNative);
			};
			try
			{
				System.Windows.Input.FocusManager.SetFocusedElement(window, firstNative);
				Assert.True(first.IsFocused);
				redirect = true;
				first.Unfocus();
				Assert.Same(secondNative, System.Windows.Input.FocusManager.GetFocusedElement(window));
				Assert.False(first.IsFocused);
				Assert.True(second.IsFocused);
			}
			finally
			{
				redirect = false;
				window.Content = null;
				first.Handler?.DisconnectHandler();
				second.Handler?.DisconnectHandler();
			}
		});
	}

	[Fact]
	public void Focus_DatePickerTextBox_SynchronizesOwnerFocus()
	{
		WpfApplicationHost.Run(_ =>
		{
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			using var app = MauiApp.CreateBuilder().UseMauiAppWPF<Application>().Build();
			var context = new WPFMauiContext(app.Services);
			var datePicker = new DatePicker();
			var native = (System.Windows.Controls.DatePicker)datePicker.ToPlatform(context);
			var other = new System.Windows.Controls.TextBox();
			var panel = new System.Windows.Controls.StackPanel();
			panel.Children.Add(native);
			panel.Children.Add(other);
			var window = new System.Windows.Window { Content = panel };
			var focused = 0;
			var unfocused = 0;
			datePicker.Focused += (_, _) => focused++;
			datePicker.Unfocused += (_, _) => unfocused++;
			try
			{
				native.ApplyTemplate();
				var text = Assert.IsAssignableFrom<System.Windows.IInputElement>(
					native.Template.FindName("PART_TextBox", native));
				System.Windows.Input.FocusManager.SetFocusedElement(window, text);
				Assert.True(datePicker.IsFocused);
				Assert.Equal(1, focused);

				System.Windows.Input.FocusManager.SetFocusedElement(window, other);
				Assert.False(datePicker.IsFocused);
				Assert.Equal(1, unfocused);
			}
			finally
			{
				window.Content = null;
				datePicker.Handler?.DisconnectHandler();
			}
		});
	}

	[Fact]
	public void Unfocus_NonOwner_DoesNotClearAnotherViewsFocus()
	{
		WpfApplicationHost.Run(_ =>
		{
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			using var app = MauiApp.CreateBuilder().UseMauiAppWPF<Application>().Build();
			var context = new WPFMauiContext(app.Services);
			var first = new Editor();
			var second = new Editor();
			var firstNative = (System.Windows.UIElement)first.ToPlatform(context);
			var secondNative = (System.Windows.UIElement)second.ToPlatform(context);
			var panel = new System.Windows.Controls.StackPanel();
			panel.Children.Add(firstNative);
			panel.Children.Add(secondNative);
			var window = new System.Windows.Window { Content = panel };
			try
			{
				System.Windows.Input.FocusManager.SetFocusedElement(window, firstNative);
				Assert.True(first.IsFocused);

				second.Handler!.Invoke(nameof(IView.Unfocus));
				Assert.Same(firstNative, System.Windows.Input.FocusManager.GetFocusedElement(window));
				Assert.True(first.IsFocused);
				Assert.False(second.IsFocused);

				first.Unfocus();
				Assert.Null(System.Windows.Input.FocusManager.GetFocusedElement(window));
				Assert.False(first.IsFocused);
			}
			finally
			{
				window.Content = null;
				first.Handler?.DisconnectHandler();
				second.Handler?.DisconnectHandler();
			}
		});
	}

	[Fact]
	public void Focus_UnfocusedHandlerRedirectsFocus_StateMatchesFinalNativeOwner()
	{
		WpfApplicationHost.Run(_ =>
		{
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			using var app = MauiApp.CreateBuilder().UseMauiAppWPF<Application>().Build();
			var context = new WPFMauiContext(app.Services);
			var first = new Editor();
			var second = new Editor();
			var third = new Editor();
			var panel = new System.Windows.Controls.StackPanel();
			var firstNative = (System.Windows.IInputElement)first.ToPlatform(context);
			var secondNative = (System.Windows.IInputElement)second.ToPlatform(context);
			var thirdNative = (System.Windows.IInputElement)third.ToPlatform(context);
			panel.Children.Add((System.Windows.UIElement)firstNative);
			panel.Children.Add((System.Windows.UIElement)secondNative);
			panel.Children.Add((System.Windows.UIElement)thirdNative);
			var window = new System.Windows.Window { Content = panel };
			var redirect = false;
			first.Unfocused += (_, _) =>
			{
				if (redirect)
					System.Windows.Input.FocusManager.SetFocusedElement(window, thirdNative);
			};
			try
			{
				System.Windows.Input.FocusManager.SetFocusedElement(window, firstNative);
				Assert.True(first.IsFocused);
				redirect = true;
				System.Windows.Input.FocusManager.SetFocusedElement(window, secondNative);

				var actual = System.Windows.Input.FocusManager.GetFocusedElement(window);
				Assert.Same(thirdNative, actual);
				Assert.False(first.IsFocused);
				Assert.False(second.IsFocused);
				Assert.True(third.IsFocused);
			}
			finally
			{
				redirect = false;
				window.Content = null;
				first.Handler?.DisconnectHandler();
				second.Handler?.DisconnectHandler();
				third.Handler?.DisconnectHandler();
			}
		});
	}

	[Fact]
	public void Focus_SearchBarNativeChildren_DoNotToggleOwnerOrFocusLayout()
	{
		WpfApplicationHost.Run(_ =>
		{
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			using var app = MauiApp.CreateBuilder().UseMauiAppWPF<Application>().Build();
			var context = new WPFMauiContext(app.Services);
			var searchBar = new SearchBar();
			var editor = new Editor();
			var layout = new VerticalStackLayout { searchBar, editor };
			var window = new System.Windows.Window { Content = layout.ToPlatform(context) };
			var nativeSearchBar = (System.Windows.Controls.Grid)searchBar.Handler!.PlatformView!;
			var text = (System.Windows.Controls.TextBox)nativeSearchBar.Children[0];
			var button = (System.Windows.Controls.Button)nativeSearchBar.Children[2];
			var events = new List<string>();
			searchBar.Focused += (_, _) => events.Add("focused");
			searchBar.Unfocused += (_, _) => events.Add("unfocused");
			layout.Focused += (_, _) => events.Add("layout focused");
			layout.Unfocused += (_, _) => events.Add("layout unfocused");
			try
			{
				System.Windows.Input.FocusManager.SetFocusedElement(window, text);
				Assert.True(searchBar.IsFocused);
				Assert.Equal(["focused"], events);

				System.Windows.Input.FocusManager.SetFocusedElement(window, button);
				Assert.True(searchBar.IsFocused);
				Assert.Equal(["focused"], events);
				Assert.False(layout.IsFocused);

				System.Windows.Input.FocusManager.SetFocusedElement(window, (System.Windows.IInputElement)editor.Handler!.PlatformView!);
				Assert.False(searchBar.IsFocused);
				Assert.Equal(["focused", "unfocused"], events);
				Assert.False(layout.IsFocused);
			}
			finally
			{
				window.Content = null;
				searchBar.Handler?.DisconnectHandler();
				editor.Handler?.DisconnectHandler();
				layout.Handler?.DisconnectHandler();
			}
		});
	}

	[Fact]
	public void Focus_LogicalFocusChanges_SynchronizeEditorState()
	{
		WpfApplicationHost.Run(_ =>
		{
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			using var app = MauiApp.CreateBuilder().UseMauiAppWPF<Application>().Build();
			var editor = new Editor();
			var handler = new EditorHandler();
			handler.SetMauiContext(new WPFMauiContext(app.Services));
			handler.SetVirtualView(editor);
			var platformView = handler.PlatformView;
			var other = new System.Windows.Controls.TextBox();
			var panel = new System.Windows.Controls.StackPanel();
			panel.Children.Add(platformView);
			panel.Children.Add(other);
			var window = new System.Windows.Window { Content = panel };
			var focused = 0;
			var unfocused = 0;
			editor.Focused += (_, _) => focused++;
			editor.Unfocused += (_, _) => unfocused++;
			try
			{
				System.Windows.Input.FocusManager.SetFocusedElement(window, platformView);
				Assert.True(editor.IsFocused);
				Assert.Equal(1, focused);

				System.Windows.Input.FocusManager.SetFocusedElement(window, other);
				Assert.False(editor.IsFocused);
				Assert.Equal(1, unfocused);

				System.Windows.Input.FocusManager.SetFocusedElement(window, platformView);
				Assert.True(editor.IsFocused);
				Assert.Equal(2, focused);
				((IElementHandler)handler).DisconnectHandler();
				Assert.False(editor.IsFocused);
				Assert.Equal(2, unfocused);

				System.Windows.Input.FocusManager.SetFocusedElement(window, other);
				System.Windows.Input.FocusManager.SetFocusedElement(window, platformView);
				Assert.False(editor.IsFocused);
				Assert.Equal(2, focused);
			}
			finally
			{
				window.Content = null;
				((IElementHandler)handler).DisconnectHandler();
			}
		});
	}

	[Fact]
	public void Focus_LayoutWithFocusableChild_ReturnsFalseWithoutMovingFocus()
	{
		WpfApplicationHost.Run(_ =>
		{
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			using var app = MauiApp.CreateBuilder().UseMauiAppWPF<Application>().Build();
			var context = new WPFMauiContext(app.Services);
			var editor = new Editor();
			var layout = new VerticalStackLayout { editor };
			var other = new System.Windows.Controls.TextBox();
			var panel = new System.Windows.Controls.StackPanel();
			panel.Children.Add((System.Windows.UIElement)layout.ToPlatform(context));
			panel.Children.Add(other);
			var window = new System.Windows.Window
			{
				Content = panel,
				ShowActivated = false,
				ShowInTaskbar = false,
			};
			try
			{
				window.Show();
				window.UpdateLayout();
				System.Windows.Input.FocusManager.SetFocusedElement(window, other);
				Assert.False(layout.Focus());
				Assert.Same(other, System.Windows.Input.FocusManager.GetFocusedElement(window));
				Assert.False(editor.IsFocused);
				Assert.False(layout.IsFocused);
			}
			finally
			{
				window.Content = null;
				window.Close();
				editor.Handler?.DisconnectHandler();
				layout.Handler?.DisconnectHandler();
			}
		});
	}

	[Fact]
	public void Unfocus_UnfocusedHandlerRefocusesSameView_LeavesViewFocused()
	{
		WpfApplicationHost.Run(_ =>
		{
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			using var app = MauiApp.CreateBuilder().UseMauiAppWPF<Application>().Build();
			var context = new WPFMauiContext(app.Services);
			var editor = new Editor();
			var native = (System.Windows.IInputElement)editor.ToPlatform(context);
			var panel = new System.Windows.Controls.StackPanel();
			panel.Children.Add((System.Windows.UIElement)native);
			var window = new System.Windows.Window { Content = panel };
			var refocus = false;
			editor.Unfocused += (_, _) =>
			{
				if (refocus)
				{
					refocus = false;
					System.Windows.Input.FocusManager.SetFocusedElement(window, native);
				}
			};
			try
			{
				System.Windows.Input.FocusManager.SetFocusedElement(window, native);
				Assert.True(editor.IsFocused);
				refocus = true;
				editor.Unfocus();
				Assert.Same(native, System.Windows.Input.FocusManager.GetFocusedElement(window));
				Assert.True(editor.IsFocused);
			}
			finally
			{
				refocus = false;
				window.Content = null;
				editor.Handler?.DisconnectHandler();
			}
		});
	}

	[Fact]
	public void Focus_InputControlsWithDisabledNativeTarget_CompleteRequestWithFalse()
	{
		WpfApplicationHost.Run(_ =>
		{
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			using var app = MauiApp.CreateBuilder().UseMauiAppWPF<Application>().Build();
			var context = new WPFMauiContext(app.Services);
			View[] views =
			[
				new Entry(), new Editor(), new SearchBar(), new Picker(), new DatePicker(),
				new CheckBox(), new Switch(), new Button(), new Slider(),
			];

			foreach (var view in views)
			{
				var platformView = (System.Windows.UIElement)view.ToPlatform(context);
				var handler = view.Handler!;
				platformView.IsEnabled = false;
				try
				{
					var request = new FocusRequest();
					handler.Invoke(nameof(IView.Focus), request);
					Assert.False(request.Result);
					Assert.False(view.Focus());
					Assert.False(view.IsFocused);
				}
				finally
				{
					((IElementHandler)handler).DisconnectHandler();
				}
			}
		});
	}

	[Fact]
	public void Focus_EditorWithoutFocusableNativeTarget_CompletesRequestWithFalse()
	{
		WpfApplicationHost.Run(_ =>
		{
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			using var app = MauiApp.CreateBuilder().UseMauiAppWPF<Application>().Build();
			var editor = new Editor();
			var handler = new EditorHandler();
			handler.SetMauiContext(new WPFMauiContext(app.Services));
			handler.SetVirtualView(editor);
			handler.PlatformView.Focusable = false;
			try
			{
				var request = new FocusRequest();
				handler.Invoke(nameof(IView.Focus), request);
				Assert.False(request.Result);
				Assert.False(editor.Focus());
				Assert.False(editor.IsFocused);
			}
			finally
			{
				((IElementHandler)handler).DisconnectHandler();
			}
		});
	}

	static System.Collections.Generic.IEnumerable<System.Windows.DependencyObject> Ancestors(System.Windows.DependencyObject? element)
	{
		for (var current = element; current != null; current = System.Windows.Media.VisualTreeHelper.GetParent(current))
			yield return current;
	}

	static System.Collections.Generic.IEnumerable<T> FindDescendants<T>(System.Windows.DependencyObject root)
		where T : System.Windows.DependencyObject
	{
		for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
		{
			var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
			if (child is T match)
				yield return match;
			foreach (var nested in FindDescendants<T>(child))
				yield return nested;
		}
	}
}
