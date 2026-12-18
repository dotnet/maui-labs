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
using WWindow = System.Windows.Window;
using WFrameworkElement = System.Windows.FrameworkElement;

namespace HandlerTests;

// Issue #961 row 8 (D16/D17): a modal page must get a handler and fill the whole window, as on WinUI.
[Collection("Window title")]
public class ModalNavigationParityTests
{
	[Fact]
	public void PushModal_OverNavigationPage_RendersFullWindowAndPopRemovesIt()
	{
		WpfApplicationHost.Run(nativeApp =>
		{
			var (app, window) = OpenWindow(nativeApp, new NavigationPage(new ContentPage { Title = "Root" }));
			var nativeWindow = (WWindow)window.Handler!.PlatformView!;
			try
			{
				var modal = new ContentPage { Content = new Label { Text = "modal" } };
				Wait(window.Navigation.PushModalAsync(modal, false));

				Assert.Single(window.Navigation.ModalStack);
				var modalNative = Assert.IsAssignableFrom<WFrameworkElement>(modal.Handler?.PlatformView);
				Assert.True(ModalNavigationManager.HasModalsOn(nativeWindow));
				nativeWindow.UpdateLayout();
				var content = (WFrameworkElement)nativeWindow.Content;
				Assert.Equal(content.ActualWidth, modalNative.ActualWidth, 1);
				Assert.Equal(content.ActualHeight, modalNative.ActualHeight, 1);

				Wait(window.Navigation.PopModalAsync(false));

				Assert.Empty(window.Navigation.ModalStack);
				Assert.False(ModalNavigationManager.HasModalsOn(nativeWindow));
				Assert.False(modalNative.IsVisible);
			}
			finally
			{
				app.CloseWindow(window);
				nativeWindow.Close();
			}
		});
	}

	[Fact]
	public void PushModal_HidesThePageUnderneathAndMovesFocusIntoTheModal_PopRestoresBoth()
	{
		WpfApplicationHost.Run(nativeApp =>
		{
			var underEntry = new Entry();
			var (app, window) = OpenWindow(nativeApp, new ContentPage { Content = underEntry });
			var nativeWindow = (WWindow)window.Handler!.PlatformView!;
			try
			{
				var underNative = (WFrameworkElement)underEntry.Handler!.PlatformView!;
				PumpUntil(() => underNative.IsLoaded);
				underNative.Focus();
				Assert.Same(underNative, FocusedElement(nativeWindow));

				var modalEntry = new Entry();
				var modal = new ContentPage { Content = modalEntry };
				Wait(window.Navigation.PushModalAsync(modal, false));
				var modalNative = (WFrameworkElement)modalEntry.Handler!.PlatformView!;
				PumpUntil(() => IsWithin(FocusedElement(nativeWindow), modalNative));

				// Covered content is out of hit testing and Tab order, as when WinUI swaps the window content.
				Assert.False(underNative.IsVisible);
				Assert.True(IsWithin(FocusedElement(nativeWindow), modalNative));

				Wait(window.Navigation.PopModalAsync(false));

				Assert.True(underNative.IsVisible);
				Assert.Same(underNative, FocusedElement(nativeWindow));
			}
			finally
			{
				app.CloseWindow(window);
				nativeWindow.Close();
			}
		});
	}

	// Issue #964: the MAUI focus state follows the modal's focus moves, and a covered view cannot take focus.
	[Fact]
	public void PushModal_CoveredEntryLosesFocusAndRejectsFocus_PopRestoresIt()
	{
		WpfApplicationHost.Run(nativeApp =>
		{
			var underEntry = new Entry();
			var (app, window) = OpenWindow(nativeApp, new ContentPage { Content = underEntry });
			var nativeWindow = (WWindow)window.Handler!.PlatformView!;
			try
			{
				var underNative = (WFrameworkElement)underEntry.Handler!.PlatformView!;
				PumpUntil(() => underNative.IsLoaded);
				nativeWindow.Activate();
				Assert.True(underEntry.Focus());
				Assert.True(underEntry.IsFocused);

				var underUnfocused = 0;
				var underFocused = 0;
				underEntry.Unfocused += (_, _) => underUnfocused++;
				underEntry.Focused += (_, _) => underFocused++;

				var modalEntry = new Entry();
				Wait(window.Navigation.PushModalAsync(new ContentPage { Content = modalEntry }, false));
				var modalNative = (WFrameworkElement)modalEntry.Handler!.PlatformView!;
				PumpUntil(() => IsWithin(FocusedElement(nativeWindow), modalNative));

				Assert.False(underEntry.IsFocused);
				Assert.Equal(1, underUnfocused);
				Assert.True(modalEntry.IsFocused);

				Assert.False(underEntry.Focus());
				Assert.False(underEntry.IsFocused);
				Assert.Equal(0, underFocused);
				Assert.True(modalEntry.IsFocused);

				Wait(window.Navigation.PopModalAsync(false));

				Assert.Same(underNative, FocusedElement(nativeWindow));
				Assert.True(underEntry.IsFocused);
				Assert.Equal(1, underFocused);
			}
			finally
			{
				app.CloseWindow(window);
				nativeWindow.Close();
			}
		});
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void PushModal_FocusOnTheCoveredViewBeforeTheModalLoads_ReturnsFalse(bool editor)
	{
		WpfApplicationHost.Run(nativeApp =>
		{
			View underView = editor ? new Editor() : new Entry();
			var (app, window) = OpenWindow(nativeApp, new ContentPage { Content = underView });
			var nativeWindow = (WWindow)window.Handler!.PlatformView!;
			try
			{
				var underNative = (WFrameworkElement)underView.Handler!.PlatformView!;
				PumpUntil(() => underNative.IsLoaded);
				nativeWindow.Activate();
				Assert.True(underView.Focus());
				Assert.True(underView.IsFocused);
				var underUnfocused = 0;
				underView.Unfocused += (_, _) => underUnfocused++;

				// An explicit background keeps the covered page visible, as on WinUI.
				var modalEntry = new Entry();
				var push = window.Navigation.PushModalAsync(new ContentPage { BackgroundColor = Microsoft.Maui.Graphics.Colors.White, Content = modalEntry }, false);
				// No pump: the overlay's Loaded has not run yet, but the covered view is already retired.
				Assert.False(underView.IsFocused);
				Assert.Equal(1, underUnfocused);
				Assert.False(underView.Focus());

				Wait(push);
				// Let the overlay's Loaded-priority FocusFirst run; it must not raise a second Unfocused.
				PumpUntil(() => modalEntry.IsFocused);
				Assert.True(modalEntry.IsFocused);
				Assert.False(underView.IsFocused);
				Assert.Equal(1, underUnfocused);
			}
			finally
			{
				app.CloseWindow(window);
				nativeWindow.Close();
			}
		});
	}

	[Theory]
	[InlineData(false, false)]
	[InlineData(true, false)]
	// The handler then runs a nested message loop, as a dialog shown from it would.
	[InlineData(false, true)]
	public void PushModal_PoppedFromTheCoveredEntrysUnfocused_RestoresIsFocused(bool animated, bool nestedLoop)
	{
		WpfApplicationHost.Run(nativeApp =>
		{
			var underEntry = new Entry();
			var (app, window) = OpenWindow(nativeApp, new ContentPage { Content = underEntry });
			var nativeWindow = (WWindow)window.Handler!.PlatformView!;
			try
			{
				var underNative = (WFrameworkElement)underEntry.Handler!.PlatformView!;
				PumpUntil(() => underNative.IsLoaded);
				nativeWindow.Activate();
				Assert.True(underEntry.Focus());
				PumpUntil(() => underNative.IsKeyboardFocusWithin);
				Assert.True(underNative.IsKeyboardFocusWithin);
				// Drain the setup's queued focus callbacks so only the restore can republish focus.
				Pump(100);
				Assert.True(underEntry.IsFocused);

				Task? pop = null;
				System.Windows.UIElement? overlay = null;
				var modalNative = (WFrameworkElement?)null;
				var focused = 0;
				underEntry.Focused += (_, _) => focused++;
				underEntry.Unfocused += (_, _) =>
				{
					overlay ??= modalNative?.Parent as System.Windows.UIElement;
					var first = pop is null;
					pop ??= window.Navigation.PopModalAsync(animated);
					if (nestedLoop && first)
					{
						var frame = new System.Windows.Threading.DispatcherFrame();
						var started = DateTime.UtcNow;
						void Spin()
						{
							if (DateTime.UtcNow - started > TimeSpan.FromMilliseconds(150))
								frame.Continue = false;
							else
								System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, Spin);
						}
						Spin();
						System.Windows.Threading.Dispatcher.PushFrame(frame);
					}
				};

				var modal = new ContentPage { BackgroundColor = Microsoft.Maui.Graphics.Colors.Transparent, Content = new Entry() };
				// The pop disconnects the handler, so keep the first platform view.
				modal.HandlerChanged += (_, _) => modalNative ??= modal.Handler?.PlatformView as WFrameworkElement;
				var pushed = DateTime.UtcNow;
				var modalEvents = new System.Collections.Generic.List<string>();
				window.ModalPushed += (_, e) => { if (ReferenceEquals(e.Modal, modal)) modalEvents.Add("pushed"); };
				window.ModalPopped += (_, e) => { if (ReferenceEquals(e.Modal, modal)) modalEvents.Add("popped"); };
				Wait(window.Navigation.PushModalAsync(modal, animated));
				Assert.NotNull(pop);
				PumpUntil(() => pop!.IsCompleted);
				Assert.True(pop!.IsCompleted, "The re-entrant pop never completed.");
				Wait(pop!);
#if !NET10_0
				// .NET 10's Controls pushes modals without animation.
				if (animated)
				{
					// Let a fade-in, had the push started one over the popped overlay, run to its end at 1.
					Assert.NotNull(overlay);
					PumpUntil(() => DateTime.UtcNow - pushed > TimeSpan.FromMilliseconds(400));
					Assert.Equal(0, overlay!.Opacity);
				}
#endif

				Assert.Empty(window.Navigation.ModalStack);
				Assert.DoesNotContain(modal, ((Microsoft.Maui.IVisualTreeElement)window).GetVisualChildren());
#if !NET10_0
				// .NET 10 presents from inside the window's own ModalPushed handler, so the pop's event nests in it.
				Assert.Equal(new[] { "pushed", "popped" }, modalEvents);
#endif
				Assert.True(underNative.IsKeyboardFocusWithin);
				Assert.True(underEntry.IsFocused);
				Assert.Equal(1, focused);
				// The pop's fade-out completed and removed the overlay; the push did not fade it back in.
				Assert.NotNull(modalNative);
				Assert.Null(WWindow.GetWindow(modalNative!));
			}
			finally
			{
				app.CloseWindow(window);
				nativeWindow.Close();
			}
		});
	}

	[Fact]
	public void PushModal_ANestedModalPoppedFromTheCoveredEntrysUnfocused_CompletesItsPop()
	{
		WpfApplicationHost.Run(nativeApp =>
		{
			var underEntry = new Entry();
			var (app, window) = OpenWindow(nativeApp, new ContentPage { Content = underEntry });
			var nativeWindow = (WWindow)window.Handler!.PlatformView!;
			try
			{
				var underNative = (WFrameworkElement)underEntry.Handler!.PlatformView!;
				PumpUntil(() => underNative.IsLoaded);
				nativeWindow.Activate();
				Assert.True(underEntry.Focus());
				PumpUntil(() => underEntry.IsFocused);

				var outer = new ContentPage { Content = new Label() };
				var nested = new ContentPage { Content = new Label() };
				Task? pop = null;
				underEntry.Unfocused += (_, _) =>
				{
					if (pop is not null)
						return;
					// The outer push is still running here; the nested push completes inside it.
					Wait(window.Navigation.PushModalAsync(nested, false));
					pop = window.Navigation.PopModalAsync(false);
				};

				Wait(window.Navigation.PushModalAsync(outer, false));
				Assert.NotNull(pop);
				PumpUntil(() => pop!.IsCompleted);
				Assert.True(pop!.IsCompleted, "The nested modal's pop never completed.");
				Wait(pop!);

				Assert.Equal(new Page[] { outer }, window.Navigation.ModalStack);
				var children = ((Microsoft.Maui.IVisualTreeElement)window).GetVisualChildren();
				Assert.DoesNotContain(nested, children);
				Assert.Contains(outer, children);
				Wait(window.Navigation.PopModalAsync(false));
			}
			finally
			{
				app.CloseWindow(window);
				nativeWindow.Close();
			}
		});
	}

#if !NET10_0
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void PushModal_WhenTheCoveredEntrysUnfocusedThrows_TakesTheOverlayDown(bool revealThrowsToo)
	{
		WpfApplicationHost.Run(nativeApp =>
		{
			var underEntry = new Entry();
			var (app, window) = OpenWindow(nativeApp, new ContentPage { Content = underEntry });
			var nativeWindow = (WWindow)window.Handler!.PlatformView!;
			try
			{
				var underNative = (WFrameworkElement)underEntry.Handler!.PlatformView!;
				PumpUntil(() => underNative.IsLoaded);
				nativeWindow.Activate();
				Assert.True(underEntry.Focus());
				PumpUntil(() => underEntry.IsFocused);
				Pump(100);
				var thrown = false;
				underEntry.Unfocused += (_, _) =>
				{
					if (thrown)
						return;
					thrown = true;
					throw new InvalidOperationException("Unfocused failed");
				};
				var revealed = 0;
				if (revealThrowsToo)
				{
					// The rollback reveals the page underneath, and an app callback on that can throw as well.
					underNative.IsVisibleChanged += (_, e) =>
					{
						if ((bool)e.NewValue && revealed++ == 0)
							throw new NotSupportedException("reveal failed");
					};
				}

				var modal = new ContentPage { Content = new Entry() };
				Assert.Throws<InvalidOperationException>(() => Wait(window.Navigation.PushModalAsync(modal, false)));
				Pump(100);

				Assert.Equal(revealThrowsToo ? 1 : 0, revealed);
				Assert.False(ModalNavigationManager.HasModalsOn(nativeWindow));
				var host = (System.Windows.Controls.Grid)nativeWindow.Content;
				// Only the base layer is left; the overlay is gone from the window.
				Assert.Single(host.Children);
				Assert.True(host.Children[0].IsHitTestVisible);
				Assert.True(underNative.IsVisible);
				Assert.True(underNative.IsKeyboardFocusWithin);
				// MAUI's IsFocused itself can't be checked: Controls leaves the Entry's IsFocused setter marked as
				// being set when its Unfocused throws, so every later IsFocused write to it is queued forever.
			}
			finally
			{
				app.CloseWindow(window);
				nativeWindow.Close();
			}
		});
	}
	[Fact]
	public void PushModal_WhenItsRollbackRevealsSeveralThrowingLayers_LeavesTheModalBelowInteractive()
	{
		WpfApplicationHost.Run(nativeApp =>
		{
			var underEntry = new Entry();
			var (app, window) = OpenWindow(nativeApp, new ContentPage { Content = underEntry });
			var nativeWindow = (WWindow)window.Handler!.PlatformView!;
			try
			{
				var underNative = (WFrameworkElement)underEntry.Handler!.PlatformView!;
				PumpUntil(() => underNative.IsLoaded);
				nativeWindow.Activate();
				var modalEntry = new Entry();
				var transparent = new ContentPage { BackgroundColor = Microsoft.Maui.Graphics.Colors.Transparent, Content = modalEntry };
				Wait(window.Navigation.PushModalAsync(transparent, false));
				var modalNative = (WFrameworkElement)modalEntry.Handler!.PlatformView!;
				PumpUntil(() => modalNative.IsLoaded);
				Assert.True(modalEntry.Focus());
				PumpUntil(() => modalEntry.IsFocused);
				Pump(100);
				var thrown = false;
				modalEntry.Unfocused += (_, _) =>
				{
					if (thrown)
						return;
					thrown = true;
					throw new InvalidOperationException("Unfocused failed");
				};
				// Both layers the rollback reveals have a callback that throws the first time.
				var revealed = 0;
				foreach (var layer in new[] { underNative, modalNative })
				{
					var raised = false;
					layer.IsVisibleChanged += (_, e) =>
					{
						if (!(bool)e.NewValue || raised)
							return;
						raised = true;
						revealed++;
						throw new NotSupportedException("reveal failed");
					};
				}

				Assert.Throws<InvalidOperationException>(() => Wait(window.Navigation.PushModalAsync(new ContentPage { Content = new Entry() }, false)));
				Pump(100);

				Assert.Equal(2, revealed);
				var host = (System.Windows.Controls.Grid)nativeWindow.Content;
				Assert.Equal(2, host.Children.Count);
				var baseLayer = host.Children[0];
				var modalLayer = host.Children[1];
				Assert.True(underNative.IsVisible);
				Assert.True(modalNative.IsVisible);
				Assert.False(baseLayer.IsHitTestVisible);
				Assert.True(modalLayer.IsHitTestVisible);
				Assert.Equal(System.Windows.Input.KeyboardNavigationMode.Continue, System.Windows.Input.KeyboardNavigation.GetTabNavigation(modalLayer));
				Assert.True(modalNative.IsKeyboardFocusWithin);
			}
			finally
			{
				app.CloseWindow(window);
				nativeWindow.Close();
			}
		});
	}
#endif

	[Fact]
	public void PushModal_WithAnExplicitBackground_KeepsThePageUnderneathVisibleButNotInteractive()
	{
		WpfApplicationHost.Run(nativeApp =>
		{
			var underEntry = new Entry();
			var (app, window) = OpenWindow(nativeApp, new ContentPage { Content = underEntry });
			var nativeWindow = (WWindow)window.Handler!.PlatformView!;
			try
			{
				var underNative = (WFrameworkElement)underEntry.Handler!.PlatformView!;
				PumpUntil(() => underNative.IsLoaded);

				// WinUI keeps the previous page when the modal sets a background, so it shows through.
				var transparent = new ContentPage { BackgroundColor = Microsoft.Maui.Graphics.Colors.Transparent, Content = new Entry() };
				Wait(window.Navigation.PushModalAsync(transparent, false));
				Assert.True(underNative.IsVisible);
				var host = (System.Windows.Controls.Grid)nativeWindow.Content;
				var baseLayer = host.Children[0];
				Assert.False(baseLayer.IsHitTestVisible);
				Assert.Equal(System.Windows.Input.KeyboardNavigationMode.None, System.Windows.Input.KeyboardNavigation.GetTabNavigation(baseLayer));

				// A default-background modal above it covers both layers beneath.
				var opaque = new ContentPage { Content = new Entry() };
				Wait(window.Navigation.PushModalAsync(opaque, false));
				Assert.False(underNative.IsVisible);
				Assert.False(((WFrameworkElement)transparent.Handler!.PlatformView!).IsVisible);

				Wait(window.Navigation.PopModalAsync(false));
				Assert.True(underNative.IsVisible);
				Wait(window.Navigation.PopModalAsync(false));
				Assert.True(baseLayer.IsHitTestVisible);
				Assert.Equal(System.Windows.Input.KeyboardNavigationMode.Continue, System.Windows.Input.KeyboardNavigation.GetTabNavigation(baseLayer));
			}
			finally
			{
				app.CloseWindow(window);
				nativeWindow.Close();
			}
		});
	}

	[Fact]
	public void ClearingModalsFromAVisibilityCallbackDuringAPush_LeavesThePageVisibleAndInteractive()
	{
		WpfApplicationHost.Run(nativeApp =>
		{
			var (app, window) = OpenWindow(nativeApp, new ContentPage { Content = new Entry() });
			var nativeWindow = (WWindow)window.Handler!.PlatformView!;
			try
			{
				var host = (System.Windows.Controls.Grid)nativeWindow.Content;
				var baseLayer = host.Children[0];
				var transparent = new ContentPage { BackgroundColor = Microsoft.Maui.Graphics.Colors.Transparent, Content = new Label { Text = "First" } };
				Wait(window.Navigation.PushModalAsync(transparent, false));
				var transparentNative = (WFrameworkElement)transparent.Handler!.PlatformView!;
				// An app reacting to its modal being covered can change the stack while it is updated.
				transparentNative.IsVisibleChanged += (_, e) =>
				{
					if (!(bool)e.NewValue)
						ModalNavigationManager.ClearModals(nativeWindow);
				};

				Wait(window.Navigation.PushModalAsync(new ContentPage { Content = new Label { Text = "Second" } }, false));

				Assert.False(ModalNavigationManager.HasModalsOn(nativeWindow));
				Assert.Equal(System.Windows.Visibility.Visible, baseLayer.Visibility);
				Assert.True(baseLayer.IsHitTestVisible);
			}
			finally
			{
				app.CloseWindow(window);
				nativeWindow.Close();
			}
		});
	}

	[Fact]
	public void PushAndPopModal_InABackgroundWindowWhileNothingHasKeyboardFocus_DoNotActivateItAndFocusOnActivation()
	{
		WpfApplicationHost.Run(nativeApp =>
		{
			var underEntry = new Entry();
			var (app, window) = OpenWindow(nativeApp, new ContentPage { Content = underEntry });
			var nativeWindow = (WWindow)window.Handler!.PlatformView!;
			var other = new WWindow { Width = 200, Height = 200 };
			try
			{
				var underNative = (WFrameworkElement)underEntry.Handler!.PlatformView!;
				PumpUntil(() => underNative.IsLoaded);
				System.Windows.Input.FocusManager.SetFocusedElement(nativeWindow, underNative);
				other.Show();
				other.Activate();
				PumpUntil(() => !nativeWindow.IsActive);
				// As when the user is in another app: no element holds keyboard focus.
				System.Windows.Input.Keyboard.ClearFocus();

				var modalEntry = new Entry();
				Wait(window.Navigation.PushModalAsync(new ContentPage { Content = modalEntry }, false));
				var modalNative = (WFrameworkElement)modalEntry.Handler!.PlatformView!;
				Pump(200);
				Assert.False(nativeWindow.IsActive);
				Assert.True(other.IsActive);

				nativeWindow.Activate();
				PumpUntil(() => modalNative.IsKeyboardFocusWithin);
				Assert.True(modalNative.IsKeyboardFocusWithin);

				other.Activate();
				PumpUntil(() => !nativeWindow.IsActive);
				System.Windows.Input.Keyboard.ClearFocus();
				Wait(window.Navigation.PopModalAsync(false));
				Pump(200);
				Assert.False(nativeWindow.IsActive);
				Assert.True(other.IsActive);

				nativeWindow.Activate();
				PumpUntil(() => underNative.IsKeyboardFocusWithin);
				Assert.True(underNative.IsKeyboardFocusWithin);
			}
			finally
			{
				other.Close();
				app.CloseWindow(window);
				nativeWindow.Close();
			}
		});
	}

	[Fact]
	public void PushTwoModals_IntoABackgroundWindow_FocusesTheTopModalOnActivation()
	{
		WpfApplicationHost.Run(nativeApp =>
		{
			var underEntry = new Entry();
			var (app, window) = OpenWindow(nativeApp, new ContentPage { Content = underEntry });
			var nativeWindow = (WWindow)window.Handler!.PlatformView!;
			var other = new WWindow { Width = 200, Height = 200 };
			try
			{
				var underNative = (WFrameworkElement)underEntry.Handler!.PlatformView!;
				PumpUntil(() => underNative.IsLoaded);
				other.Show();
				other.Activate();
				PumpUntil(() => !nativeWindow.IsActive);

				var firstEntry = new Entry();
				var secondEntry = new Entry();
				Wait(window.Navigation.PushModalAsync(new ContentPage { Content = firstEntry }, false));
				Wait(window.Navigation.PushModalAsync(new ContentPage { Content = secondEntry }, false));
				var secondNative = (WFrameworkElement)secondEntry.Handler!.PlatformView!;
				Pump(200);
				Assert.False(nativeWindow.IsActive);

				nativeWindow.Activate();
				PumpUntil(() => secondNative.IsKeyboardFocusWithin);
				Assert.True(secondNative.IsKeyboardFocusWithin);
				Assert.False(((WFrameworkElement)firstEntry.Handler!.PlatformView!).IsKeyboardFocusWithin);
			}
			finally
			{
				other.Close();
				app.CloseWindow(window);
				nativeWindow.Close();
			}
		});
	}

	[Fact]
	public void PushTwoModalsAndPopOne_InABackgroundWindow_FocusesTheRevealedModalOnActivation()
	{
		WpfApplicationHost.Run(nativeApp =>
		{
			var underEntry = new Entry();
			var (app, window) = OpenWindow(nativeApp, new ContentPage { Content = underEntry });
			var nativeWindow = (WWindow)window.Handler!.PlatformView!;
			var other = new WWindow { Width = 200, Height = 200 };
			try
			{
				var underNative = (WFrameworkElement)underEntry.Handler!.PlatformView!;
				PumpUntil(() => underNative.IsLoaded);
				underNative.Focus();
				PumpUntil(() => underNative.IsKeyboardFocusWithin);
				other.Show();
				other.Activate();
				PumpUntil(() => !nativeWindow.IsActive);

				var firstEntry = new Entry();
				Wait(window.Navigation.PushModalAsync(new ContentPage { Content = firstEntry }, false));
				Wait(window.Navigation.PushModalAsync(new ContentPage { Content = new Entry() }, false));
				Pump(100);
				Wait(window.Navigation.PopModalAsync(false));
				var firstNative = (WFrameworkElement)firstEntry.Handler!.PlatformView!;
				Pump(200);
				Assert.False(nativeWindow.IsActive);

				nativeWindow.Activate();
				PumpUntil(() => firstNative.IsKeyboardFocusWithin);
				Assert.True(firstNative.IsKeyboardFocusWithin);
				Assert.False(underNative.IsKeyboardFocusWithin);
			}
			finally
			{
				other.Close();
				app.CloseWindow(window);
				nativeWindow.Close();
			}
		});
	}

	[Fact]
	public void PushAndPopModal_InABackgroundWindow_DoNotActivateItOrTakeTheOtherWindowsFocus()
	{
		// An editable ComboBox forwards logical focus to its text box with Focus(); writing a background
		// window's logical focus must not let that pull keyboard focus away from the other window.
		WpfHandlers.PickerHandler.Mapper.AppendToMapping("ModalParityEditable", (handler, view) =>
		{
			if (view is Picker { AutomationId: "modal-parity-editable" })
				handler.PlatformView.IsEditable = true;
		});
		WpfApplicationHost.Run(nativeApp =>
		{
			var underEntry = new Entry();
			var (app, window) = OpenWindow(nativeApp, new ContentPage { Content = underEntry });
			var nativeWindow = (WWindow)window.Handler!.PlatformView!;
			var otherBox = new System.Windows.Controls.TextBox();
			var other = new WWindow { Width = 200, Height = 200, Content = otherBox };
			try
			{
				var underNative = (WFrameworkElement)underEntry.Handler!.PlatformView!;
				PumpUntil(() => underNative.IsLoaded);
				System.Windows.Input.FocusManager.SetFocusedElement(nativeWindow, underNative);
				other.Show();
				other.Activate();
				PumpUntil(() => !nativeWindow.IsActive);
				otherBox.Focus();
				PumpUntil(() => otherBox.IsKeyboardFocused);

				var picker = new Picker { AutomationId = "modal-parity-editable" };
				Wait(window.Navigation.PushModalAsync(new ContentPage { Content = picker }, false));
				var pickerNative = (WFrameworkElement)picker.Handler!.PlatformView!;
				Pump(200);

				// Activating the window would steal the user's focus from the other window.
				Assert.False(nativeWindow.IsActive);
				Assert.True(otherBox.IsKeyboardFocused);
				// Nor may activating it later restore focus to the page the modal covers.
				Assert.False(IsWithin(FocusedElement(nativeWindow), underNative));

				nativeWindow.Activate();
				PumpUntil(() => pickerNative.IsKeyboardFocusWithin);
				Assert.True(pickerNative.IsKeyboardFocusWithin);

				other.Activate();
				PumpUntil(() => !nativeWindow.IsActive);
				otherBox.Focus();
				PumpUntil(() => otherBox.IsKeyboardFocused);
				Wait(window.Navigation.PopModalAsync(false));
				Pump(200);
				Assert.False(nativeWindow.IsActive);
				Assert.True(otherBox.IsKeyboardFocused);

				nativeWindow.Activate();
				PumpUntil(() => underNative.IsKeyboardFocusWithin);
				Assert.True(underNative.IsKeyboardFocusWithin);
			}
			finally
			{
				other.Close();
				app.CloseWindow(window);
				nativeWindow.Close();
			}
		});
	}

	[Fact]
	public void PopModal_InABackgroundWindow_WhenTheSavedFocusIsGoneByActivation_FocusesTheRevealedModal()
	{
		WpfApplicationHost.Run(nativeApp =>
		{
			var (app, window) = OpenWindow(nativeApp, new ContentPage { Content = new Entry() });
			var nativeWindow = (WWindow)window.Handler!.PlatformView!;
			var other = new WWindow { Width = 200, Height = 200 };
			try
			{
				var firstEntry = new Entry();
				var savedEntry = new Entry();
				var revealed = new VerticalStackLayout { firstEntry, savedEntry };
				Wait(window.Navigation.PushModalAsync(new ContentPage { Content = revealed }, false));
				var savedNative = (WFrameworkElement)savedEntry.Handler!.PlatformView!;
				PumpUntil(() => savedNative.IsLoaded);
				savedNative.Focus();
				PumpUntil(() => savedNative.IsKeyboardFocused);
				Wait(window.Navigation.PushModalAsync(new ContentPage { Content = new Entry() }, false));

				other.Show();
				other.Activate();
				PumpUntil(() => !nativeWindow.IsActive);
				System.Windows.Input.Keyboard.ClearFocus();
				Wait(window.Navigation.PopModalAsync(false));
				savedEntry.IsVisible = false;
				Pump(200);
				Assert.False(nativeWindow.IsActive);

				nativeWindow.Activate();
				var revealedNative = (WFrameworkElement)revealed.Handler!.PlatformView!;
				PumpUntil(() => revealedNative.IsKeyboardFocusWithin);
				Assert.True(((WFrameworkElement)firstEntry.Handler!.PlatformView!).IsKeyboardFocusWithin);
			}
			finally
			{
				other.Close();
				app.CloseWindow(window);
				nativeWindow.Close();
			}
		});
	}

	[Fact]
	public void PushModal_WithNothingFocusable_StillTakesFocusFromTheCoveredPage()
	{
		WpfApplicationHost.Run(nativeApp =>
		{
			var underEntry = new Entry();
			var (app, window) = OpenWindow(nativeApp, new ContentPage { Content = underEntry });
			var nativeWindow = (WWindow)window.Handler!.PlatformView!;
			try
			{
				var underNative = (WFrameworkElement)underEntry.Handler!.PlatformView!;
				PumpUntil(() => underNative.IsLoaded);
				underNative.Focus();
				Assert.Same(underNative, FocusedElement(nativeWindow));

				// A transparent modal leaves the Entry visible; typing must not keep editing it.
				var modal = new ContentPage { BackgroundColor = Microsoft.Maui.Graphics.Colors.Transparent, Content = new Label { Text = "Busy" } };
				Wait(window.Navigation.PushModalAsync(modal, false));
				var modalNative = (WFrameworkElement)modal.Handler!.PlatformView!;
				PumpUntil(() => !IsWithin(FocusedElement(nativeWindow), underNative));

				Assert.True(underNative.IsVisible);
				Assert.False(IsWithin(FocusedElement(nativeWindow), underNative));
				Assert.True(IsWithin(modalNative, (WFrameworkElement)FocusedElement(nativeWindow)!));

				Wait(window.Navigation.PopModalAsync(false));
				Assert.Same(underNative, FocusedElement(nativeWindow));
			}
			finally
			{
				app.CloseWindow(window);
				nativeWindow.Close();
			}
		});
	}

	[Fact]
	public void ModalFocusGuard_HandlesContentElementsAndBlocksOnlyCoveredLayers()
	{
		WpfApplicationHost.Run(nativeApp =>
		{
			var (app, window) = OpenWindow(nativeApp, new ContentPage { Content = new Entry() });
			var nativeWindow = (WWindow)window.Handler!.PlatformView!;
			try
			{
				var first = new ContentPage { BackgroundColor = Microsoft.Maui.Graphics.Colors.Transparent, Content = new Label { Text = "First" } };
				Wait(window.Navigation.PushModalAsync(first, false));
				var firstOverlay = (System.Windows.Controls.Grid)((WFrameworkElement)first.Handler!.PlatformView!).Parent;
				// A Hyperlink is a focusable ContentElement, not a Visual.
				var link = new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run("link"));
				firstOverlay.Children.Add(new System.Windows.Controls.TextBlock(link));
				PumpUntil(() => link.IsLoaded);

				Assert.False(RaisePreviewGotFocus(link));

				Wait(window.Navigation.PushModalAsync(new ContentPage { Content = new Label { Text = "Second" } }, false));
				Assert.True(RaisePreviewGotFocus(link));

				// Chrome the window places in the host beside the page (the menu bar) is not covered.
				var chromeLink = new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run("menu"));
				((System.Windows.Controls.Grid)nativeWindow.Content).Children.Insert(0, new System.Windows.Controls.TextBlock(chromeLink));
				PumpUntil(() => chromeLink.IsLoaded);
				Assert.False(RaisePreviewGotFocus(chromeLink));

				Wait(window.Navigation.PopModalAsync(false));
				Assert.False(RaisePreviewGotFocus(link));
			}
			finally
			{
				app.CloseWindow(window);
				nativeWindow.Close();
			}
		});

		static bool RaisePreviewGotFocus(System.Windows.Documents.Hyperlink target)
		{
			var args = new System.Windows.Input.KeyboardFocusChangedEventArgs(
				System.Windows.Input.Keyboard.PrimaryDevice, Environment.TickCount, null, target)
			{
				RoutedEvent = System.Windows.Input.Keyboard.PreviewGotKeyboardFocusEvent,
			};
			target.RaiseEvent(args);
			return args.Handled;
		}
	}

	[Fact]
	public void PushModal_BeforeTheWindowIsOpened_IsPresentedWhenItOpens()
	{
		WpfApplicationHost.Run(nativeApp =>
		{
			var root = new ContentPage { Title = "Root" };
			var window = new Window(new NavigationPage(root)) { Width = 800, Height = 600 };
			var modal = new ContentPage { Content = new Label { Text = "modal" } };
			Wait(window.Navigation.PushModalAsync(modal, false));

			var app = CreateApp(nativeApp);
			app.OpenWindow(window);
			var nativeWindow = (WWindow)window.Handler!.PlatformView!;
			try
			{
				PumpUntil(() => ModalNavigationManager.HasModalsOn(nativeWindow));
				Assert.True(ModalNavigationManager.HasModalsOn(nativeWindow));
				Assert.IsAssignableFrom<WFrameworkElement>(modal.Handler?.PlatformView);
			}
			finally
			{
				app.CloseWindow(window);
				nativeWindow.Close();
			}
		});
	}

	[Fact]
	public void PushModalNavigationPage_OverShell_LeavesTheShellPageInTheContentArea()
	{
		WpfApplicationHost.Run(nativeApp =>
		{
			var shellPage = new ContentPage { Title = "Shell page" };
			var shell = new Shell { Items = { new ShellContent { Content = shellPage } } };
			var (app, window) = OpenWindow(nativeApp, shell);
			var nativeWindow = (WWindow)window.Handler!.PlatformView!;
			try
			{
				var inner = new ContentPage { Content = new Label { Text = "modal" } };
				Wait(window.Navigation.PushModalAsync(new NavigationPage(inner), false));
				PumpUntil(() => inner.Handler is not null);
				nativeWindow.UpdateLayout();

				// Shell.CurrentPage reports the NavigationPage's inner page; it belongs to the modal only.
				var innerNative = Assert.IsAssignableFrom<WFrameworkElement>(inner.Handler?.PlatformView);
				Assert.True(innerNative.IsVisible);
				var shellNative = Assert.IsAssignableFrom<WFrameworkElement>(shellPage.Handler?.PlatformView);
				Assert.NotNull(System.Windows.Media.VisualTreeHelper.GetParent(shellNative));
			}
			finally
			{
				app.CloseWindow(window);
				nativeWindow.Close();
			}
		});
	}

	[Fact]
	public void PushModal_OverShell_IsNotRenderedAsTheShellCurrentPage()
	{
		WpfApplicationHost.Run(nativeApp =>
		{
			var shellPage = new ContentPage { Title = "Shell page" };
			var shell = new Shell { Items = { new ShellContent { Content = shellPage } } };
			var (app, window) = OpenWindow(nativeApp, shell);
			var nativeWindow = (WWindow)window.Handler!.PlatformView!;
			try
			{
				var modal = new ContentPage { Content = new Label { Text = "modal" } };
				Wait(window.Navigation.PushModalAsync(modal, false));
				nativeWindow.UpdateLayout();

				var modalNative = Assert.IsAssignableFrom<WFrameworkElement>(modal.Handler?.PlatformView);
				var content = (WFrameworkElement)nativeWindow.Content;
				Assert.Equal(content.ActualWidth, modalNative.ActualWidth, 1);
				Assert.Equal(content.ActualHeight, modalNative.ActualHeight, 1);

				Wait(window.Navigation.PopModalAsync(false));
				Assert.False(ModalNavigationManager.HasModalsOn(nativeWindow));
			}
			finally
			{
				app.CloseWindow(window);
				nativeWindow.Close();
			}
		});
	}

	[Fact]
	public void ReplacingWindowPage_WhileAModalIsOpen_ShowsTheNewPageWithoutTheModal()
	{
		WpfApplicationHost.Run(nativeApp =>
		{
			var (app, window) = OpenWindow(nativeApp, new ContentPage { Title = "Old root" });
			var nativeWindow = (WWindow)window.Handler!.PlatformView!;
			try
			{
				var modal = new ContentPage { Content = new Label { Text = "modal" } };
				Wait(window.Navigation.PushModalAsync(modal, false));
				Assert.True(ModalNavigationManager.HasModalsOn(nativeWindow));

				var newRootLabel = new Label { Text = "new root" };
				window.Page = new ContentPage { Content = newRootLabel };
				PumpUntil(() => !ModalNavigationManager.HasModalsOn(nativeWindow));

				Assert.Empty(window.Navigation.ModalStack);
				Assert.False(ModalNavigationManager.HasModalsOn(nativeWindow));
				var newRootNative = (WFrameworkElement)newRootLabel.Handler!.PlatformView!;
				PumpUntil(() => newRootNative.IsVisible);
				Assert.True(newRootNative.IsVisible);
			}
			finally
			{
				app.CloseWindow(window);
				nativeWindow.Close();
			}
		});
	}

	// Issue #964: in a background window WPF hands an empty logical focus to UIElement.Focus() callers,
	// which must not let a covered view report focus.
	[Fact]
	public void PushModal_InInactiveWindow_CoveredEntryRejectsFocus()
	{
		WpfApplicationHost.Run(nativeApp =>
		{
			var underEntry = new Entry();
			var (app, window) = OpenWindow(nativeApp, new ContentPage { Content = underEntry });
			var nativeWindow = (WWindow)window.Handler!.PlatformView!;
			var other = new WWindow { Width = 200, Height = 100, Content = new System.Windows.Controls.TextBox() };
			try
			{
				var underNative = (WFrameworkElement)underEntry.Handler!.PlatformView!;
				PumpUntil(() => underNative.IsLoaded);
				nativeWindow.Activate();
				Assert.True(underEntry.Focus());

				other.Show();
				other.Activate();
				PumpUntil(() => other.IsActive && !nativeWindow.IsActive);

				var underUnfocused = 0;
				var underFocused = 0;
				underEntry.Unfocused += (_, _) => underUnfocused++;
				underEntry.Focused += (_, _) => underFocused++;

				Wait(window.Navigation.PushModalAsync(new ContentPage { Content = new Label { Text = "modal" } }, false));
				Pump(100);

				Assert.False(underEntry.IsFocused);
				Assert.Equal(1, underUnfocused);

				Assert.False(underEntry.Focus());
				Pump(100);
				Assert.False(underEntry.IsFocused);
				Assert.Equal(0, underFocused);
				Assert.False(nativeWindow.IsActive);
			}
			finally
			{
				other.Close();
				app.CloseWindow(window);
				nativeWindow.Close();
			}
		});
	}

	[Fact]
	public void PushModal_OverAppContent_RestoresTheAppsOwnLocalValuesAndBindingsOnPop()
	{
		WpfApplicationHost.Run(nativeApp =>
		{
			var app = CreateApp(nativeApp);
			var context = new WPFMauiContext(app.Handler!.MauiContext!.Services);
			var source = new System.Windows.Controls.CheckBox();
			var content = new System.Windows.Controls.StackPanel { IsHitTestVisible = false };
			System.Windows.Input.KeyboardNavigation.SetTabNavigation(content, System.Windows.Input.KeyboardNavigationMode.Cycle);
			// A two-way binding would write anything the modal set on the content back into the app.
			System.Windows.Data.BindingOperations.SetBinding(content, System.Windows.UIElement.VisibilityProperty,
				new System.Windows.Data.Binding(nameof(System.Windows.Controls.CheckBox.Visibility))
				{
					Source = source,
					Mode = System.Windows.Data.BindingMode.TwoWay,
					UpdateSourceTrigger = System.Windows.Data.UpdateSourceTrigger.PropertyChanged,
				});
			var nativeWindow = new WWindow { Content = content, Width = 400, Height = 300, ShowActivated = false };
			try
			{
				nativeWindow.Show();
				ModalNavigationManager.PushModal(nativeWindow, new ContentPage { Content = new Label { Text = "modal" } }, context, false);
				Assert.False(content.IsVisible);
				Assert.Equal(System.Windows.Visibility.Visible, source.Visibility);

				ModalNavigationManager.PopModal(nativeWindow, false);
				Assert.False(ModalNavigationManager.HasModalsOn(nativeWindow));
				Assert.False(content.IsHitTestVisible);
				Assert.Equal(System.Windows.Input.KeyboardNavigationMode.Cycle, System.Windows.Input.KeyboardNavigation.GetTabNavigation(content));
				Assert.NotNull(System.Windows.Data.BindingOperations.GetBindingExpression(content, System.Windows.UIElement.VisibilityProperty));
				Assert.Equal(System.Windows.Visibility.Visible, content.Visibility);

				source.Visibility = System.Windows.Visibility.Collapsed;
				Assert.Equal(System.Windows.Visibility.Collapsed, content.Visibility);
			}
			finally
			{
				nativeWindow.Close();
			}
		});
	}

	[Fact]
	public void PushModal_InAnAppWithAnImplicitDecoratorStyle_KeepsTheContentVisibleAfterPop()
	{
		WpfApplicationHost.Run(nativeApp =>
		{
			var app = CreateApp(nativeApp);
			var context = new WPFMauiContext(app.Handler!.MauiContext!.Services);
			var content = new System.Windows.Controls.StackPanel();
			var style = new System.Windows.Style(typeof(System.Windows.Controls.Decorator));
			style.Setters.Add(new System.Windows.Setter(System.Windows.UIElement.VisibilityProperty, System.Windows.Visibility.Collapsed));
			var nativeWindow = new WWindow { Content = content, Width = 400, Height = 300, ShowActivated = false };
			nativeWindow.Resources.Add(typeof(System.Windows.Controls.Decorator), style);
			try
			{
				nativeWindow.Show();
				ModalNavigationManager.PushModal(nativeWindow, new ContentPage { Content = new Label { Text = "modal" } }, context, false);
				ModalNavigationManager.PopModal(nativeWindow, false);
				nativeWindow.UpdateLayout();
				Assert.True(content.IsVisible);
			}
			finally
			{
				nativeWindow.Close();
			}
		});
	}

	static (Application App, Window Window) OpenWindow(System.Windows.Application nativeApp, Page page)
	{
		var app = CreateApp(nativeApp);
		var window = new Window(page) { Width = 800, Height = 600 };
		app.OpenWindow(window);
		return (app, window);
	}

	static Application CreateApp(System.Windows.Application nativeApp)
	{
		DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
		var builder = MauiApp.CreateBuilder().UseMauiAppWPF<Application>();
		builder.Services.AddSingleton(nativeApp);
		var mauiApp = builder.Build();
		var appContext = new WPFMauiContext(mauiApp.Services);
		var app = (Application)appContext.Services.GetRequiredService<IApplication>();
		var appHandler = new WpfHandlers.ApplicationHandler();
		appHandler.SetMauiContext(appContext);
		appHandler.SetVirtualView(app);
		return app;
	}

	static System.Windows.DependencyObject? FocusedElement(WWindow window)
		=> System.Windows.Input.FocusManager.GetFocusedElement(window) as System.Windows.DependencyObject;

	static bool IsWithin(System.Windows.DependencyObject? element, WFrameworkElement ancestor)
		=> element is not null && (ReferenceEquals(element, ancestor) || ancestor.IsAncestorOf(element));

	static void Pump(int milliseconds)
	{
		var deadline = DateTime.UtcNow.AddMilliseconds(milliseconds);
		PumpUntil(() => DateTime.UtcNow >= deadline);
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

	static void Wait(Task task)
	{
		var frame = new DispatcherFrame();
		task.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
		if (!task.IsCompleted)
			System.Windows.Threading.Dispatcher.PushFrame(frame);
		task.GetAwaiter().GetResult();
	}
}
