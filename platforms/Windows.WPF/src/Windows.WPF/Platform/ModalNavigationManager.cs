#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using WGrid = System.Windows.Controls.Grid;
using WBorder = System.Windows.Controls.Border;
using WWindow = System.Windows.Window;

namespace Microsoft.Maui.Platforms.Windows.WPF
{
	/// <summary>
	/// Manages modal page presentation for MAUI on WPF.
	/// State is stored per-WWindow via an attached DependencyProperty so multiple
	/// windows can each maintain their own modal stack independently.
	/// </summary>
	public static class ModalNavigationManager
	{
		sealed class ModalContext
		{
			public WGrid OverlayHost { get; }
			public UIElement Base { get; }
			public List<(IView Page, FrameworkElement Overlay, IInputElement? PreviousFocus, bool ShowsBelow)> Stack { get; } = new();
			public HashSet<FrameworkElement> Closing { get; } = new();
			public bool Updating { get; set; }
			public bool UpdatePending { get; set; }
			public EventHandler? PendingActivation { get; set; }
			public ModalContext(WGrid overlayHost, UIElement baseContent)
			{
				OverlayHost = overlayHost;
				Base = baseContent;
			}
		}

		static readonly DependencyProperty ModalContextProperty = DependencyProperty.RegisterAttached(
			"ModalContext", typeof(ModalContext), typeof(WWindow),
			new PropertyMetadata(null));

		static ModalContext? GetContext(WWindow window) => (ModalContext?)window.GetValue(ModalContextProperty);
		static void SetContext(WWindow window, ModalContext value) => window.SetValue(ModalContextProperty, value);

		/// <summary>
		/// Ensures the modal overlay host is set up in the WWindow.
		/// Idempotent and safe to call multiple times for the same window.
		/// </summary>
		public static void EnsureOverlayHost(WWindow window)
		{
			if (window == null) return;
			if (GetContext(window) != null) return;

			var existingContent = window.Content as UIElement;
			if (existingContent == null) return;

			// Wrap existing content in a Grid that can host modal overlays. The content itself sits in
			// a layer this manager owns, so covering it never touches the app's own values or bindings.
			var host = new WGrid();
			window.Content = host;
			var baseLayer = new System.Windows.Controls.Decorator { Child = existingContent, Style = null };
			host.Children.Add(baseLayer);

			var ctx = new ModalContext(host, baseLayer);
			SetContext(window, ctx);

			// Keyboard focus and access keys belong to the top presentation only, however they are
			// requested (programmatically, by mnemonic, or from a covered element that kept focus).
			host.AddHandler(System.Windows.Input.Keyboard.PreviewGotKeyboardFocusEvent,
				new System.Windows.Input.KeyboardFocusChangedEventHandler((s, e) =>
				{
					if (e.NewFocus is DependencyObject target && IsCovered(ctx, target))
						e.Handled = true;
				}), handledEventsToo: true);
			host.AddHandler(System.Windows.Input.AccessKeyManager.AccessKeyPressedEvent,
				new System.Windows.Input.AccessKeyPressedEventHandler((s, e) =>
				{
					if (e.OriginalSource is DependencyObject source && IsCovered(ctx, source))
					{
						e.Target = null;
						e.Handled = true;
					}
				}), handledEventsToo: true);
		}

		static UIElement TopLayer(ModalContext ctx) => ctx.Stack.Count > 0 ? ctx.Stack[^1].Overlay : ctx.Base;

		// Only the page and the modals beneath the top one are covered; anything else (other windows,
		// the menu bar the window places in the host, unowned popups) is left alone.
		static bool IsCovered(ModalContext ctx, DependencyObject element)
		{
			if (ctx.Stack.Count == 0 || IsWithin(element, ctx.Stack[^1].Overlay))
				return false;
			if (IsWithin(element, ctx.Base))
				return true;
			for (var i = 0; i < ctx.Stack.Count - 1; i++)
				if (IsWithin(element, ctx.Stack[i].Overlay))
					return true;
			return false;
		}

		/// <summary>Whether <paramref name="element"/> sits under a modal in its window and so cannot take focus.</summary>
		internal static bool IsCoveredByModal(DependencyObject element) =>
			WWindow.GetWindow(element) is { } window && GetContext(window) is { } ctx && IsCovered(ctx, element);

		// Walks visual parents, falling back to logical parents so content elements (Hyperlink) resolve
		// to the layer that owns them. Popup content stops at the PopupRoot, so it is never "within".
		static bool IsWithin(DependencyObject? element, DependencyObject ancestor)
		{
			for (var current = element; current is not null;)
			{
				if (ReferenceEquals(current, ancestor))
					return true;
				var parent = current is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(current) : null;
				current = parent ?? LogicalTreeHelper.GetParent(current);
			}
			return false;
		}

		static WWindow? ResolveWindow(WWindow? explicitWindow)
		{
			if (explicitWindow != null) return explicitWindow;

			// Prefer the active window so modals appear on the right window in multi-window apps.
			var app = System.Windows.Application.Current;
			if (app == null) return null;
			foreach (var w in app.Windows.OfType<WWindow>())
			{
				if (w.IsActive) return w;
			}
			return app.MainWindow;
		}

		/// <summary>
		/// Push a modal page with optional animation.
		/// </summary>
		public static void PushModal(IView page, IMauiContext mauiContext, bool animated = true)
			=> PushModal(null, page, mauiContext, animated);

		/// <summary>
		/// Push a modal page on a specific window.
		/// </summary>
		public static void PushModal(WWindow? window, IView page, IMauiContext mauiContext, bool animated = true)
		{
			window = ResolveWindow(window);
			if (window == null) return;

			EnsureOverlayHost(window);
			var ctx = GetContext(window);
			if (ctx == null) return;

			if (ctx.Stack.Exists(entry => ReferenceEquals(entry.Page, page)))
				return;

			var platformView = (FrameworkElement)Microsoft.Maui.Platform.ElementExtensions.ToPlatform((IElement)page, mauiContext);
			(platformView.Parent as System.Windows.Controls.Panel)?.Children.Remove(platformView);

			// Like WinUI, the modal page fills the whole window (above Shell flyout and
			// navigation chrome). WinUI removes the page beneath unless the modal sets a background,
			// so a modal with the default background shows the window background behind it, while one
			// with an explicit (possibly transparent) background lets the page beneath show through.
			var showsBelow = page.Background is not null;
			// The overlay can hold focus itself (see FocusFirst), so keyboard input leaves the covered
			// page even when the modal has nothing focusable.
			var overlay = new WGrid { FocusVisualStyle = null };
			if (showsBelow)
				overlay.Background = Brushes.Transparent;
			else
				overlay.SetBinding(System.Windows.Controls.Panel.BackgroundProperty,
					new System.Windows.Data.Binding(nameof(WWindow.Background)) { Source = window });
			overlay.Children.Add(platformView);

			ctx.Stack.Add((page, overlay, System.Windows.Input.FocusManager.GetFocusedElement(window), showsBelow));
			ctx.OverlayHost.Children.Add(overlay);
			UpdateInteractivity(ctx);
			// Retire covered focus now, not only once the overlay loads, so no view reads focused (and
			// Controls' "already focused" Focus() shortcut cannot succeed) behind the modal meanwhile.
			if (ReferenceEquals(TopLayer(ctx), overlay))
				FocusTracker.UnfocusWhere(overlay, element => IsCovered(ctx, element));
			FocusFirst(ctx, overlay);

			// A focus callback above may already have popped this modal; don't fade its overlay back in
			// over the pop's fade-out.
			if (animated && ctx.Stack.Exists(entry => ReferenceEquals(entry.Overlay, overlay)))
			{
				var fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(250))
				{
					EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
				};
				overlay.BeginAnimation(UIElement.OpacityProperty, fadeIn);
			}
		}

		// Only the top presentation takes input. A covered layer stays visible only while every modal
		// above it has an explicit background (WinUI keeps it in the window then); otherwise it is
		// hidden, keeping its layout so nothing re-measures. Visible covered layers are taken out of
		// hit testing and keyboard navigation so the modal keeps input and focus. ShowsBelow is decided
		// when the modal is pushed, as on WinUI. WinUI removes only the page directly beneath a
		// default-background modal; hiding every layer beneath it is deliberately stricter here so a
		// later transparent modal cannot reveal pages that WinUI would have kept covered.
		static void UpdateInteractivity(ModalContext ctx)
		{
			// Visibility changes can run app callbacks that change the stack (and update it again).
			// A nested update only marks the state dirty; the outermost one reapplies the live stack
			// until it settles, so a stale pass cannot overwrite a newer one.
			if (ctx.Updating)
			{
				ctx.UpdatePending = true;
				return;
			}
			ctx.Updating = true;
			try
			{
				var passes = 0;
				do
				{
					ctx.UpdatePending = false;
					var stack = ctx.Stack.ToArray();
					var top = stack.Length - 1;
					var visible = true;
					for (var i = top; i >= 0; i--)
					{
						SetLayer(stack[i].Overlay, visible, interactive: i == top);
						visible &= stack[i].ShowsBelow;
					}
					SetLayer(ctx.Base, visible, interactive: top < 0);
				}
				while (ctx.UpdatePending && ++passes < 16);
			}
			finally
			{
				ctx.Updating = false;
			}
			// A callback that keeps changing the stack is reconciled on a later turn rather than looped forever.
			if (ctx.UpdatePending)
				ctx.OverlayHost.Dispatcher.BeginInvoke(new Action(() =>
				{
					if (ctx.UpdatePending)
						UpdateInteractivity(ctx);
				}));
		}

		// Every layer is an element this manager owns (the base layer wraps the app's content), so
		// its local values can be set and cleared freely.
		static void SetLayer(UIElement layer, bool visible, bool interactive)
		{
			if (visible)
				layer.ClearValue(UIElement.VisibilityProperty);
			else
				layer.Visibility = System.Windows.Visibility.Hidden;
			if (interactive)
			{
				layer.ClearValue(UIElement.IsHitTestVisibleProperty);
				layer.ClearValue(System.Windows.Input.KeyboardNavigation.TabNavigationProperty);
				layer.ClearValue(System.Windows.Input.KeyboardNavigation.DirectionalNavigationProperty);
				layer.ClearValue(System.Windows.Input.KeyboardNavigation.ControlTabNavigationProperty);
			}
			else
			{
				layer.IsHitTestVisible = false;
				System.Windows.Input.KeyboardNavigation.SetTabNavigation(layer, System.Windows.Input.KeyboardNavigationMode.None);
				System.Windows.Input.KeyboardNavigation.SetDirectionalNavigation(layer, System.Windows.Input.KeyboardNavigationMode.None);
				System.Windows.Input.KeyboardNavigation.SetControlTabNavigation(layer, System.Windows.Input.KeyboardNavigationMode.None);
			}
		}

		static void FocusFirst(ModalContext ctx, FrameworkElement overlay)
		{
			void Focus(bool activating)
			{
				if (!overlay.IsVisible || !ReferenceEquals(TopLayer(ctx), overlay))
					return;
				// Covered views are unfocused even where WPF keeps their logical focus (an inactive window,
				// a nested focus scope, or a modal with nothing focusable).
				FocusTracker.UnfocusWhere(overlay, element => IsCovered(ctx, element));
				if (WWindow.GetWindow(overlay) is { IsActive: false } inactive)
				{
					// Taking keyboard focus would activate a background window, so focus the modal once the
					// window activates; until then the window must not restore focus to the page it covers.
					ForgetCoveredFocus(ctx, inactive);
					WhenActivated(ctx, inactive, () =>
					{
						Focus(activating: true);
						// Activation can still restore the window's earlier keyboard focus afterwards.
						overlay.Dispatcher.BeginInvoke(new Action(() => Focus(activating: false)), System.Windows.Threading.DispatcherPriority.Input);
					});
					return;
				}
				// On activation, take focus in Tab order unless it already arrived in the modal.
				if (activating ? !overlay.IsKeyboardFocusWithin : !HasFocusWithin(overlay))
				{
					overlay.MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.First));
					if (!overlay.IsKeyboardFocusWithin && (activating || !HasFocusWithin(overlay)))
						FocusOverlay(overlay);
				}
				// A covered control can veto losing keyboard focus (for example while validating);
				// it must not keep receiving keystrokes, and ClearFocus bypasses that veto.
				if (ClearCoveredKeyboardFocus(ctx))
				{
					overlay.MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.First));
					if (!overlay.IsKeyboardFocusWithin)
						FocusOverlay(overlay);
				}
			}

			if (overlay.IsLoaded)
				Focus(activating: false);
			else
			{
				// Until the modal loads, keystrokes must not reach the page it covers.
				ClearCoveredKeyboardFocus(ctx);
				overlay.Dispatcher.BeginInvoke(new Action(() => Focus(activating: false)), System.Windows.Threading.DispatcherPriority.Loaded);
			}
		}

		static bool ClearCoveredKeyboardFocus(ModalContext ctx)
		{
			if (System.Windows.Input.Keyboard.FocusedElement is not DependencyObject keyboard || !IsCovered(ctx, keyboard))
				return false;
			System.Windows.Input.Keyboard.ClearFocus();
			return true;
		}

		// Holds focus on the overlay itself, outside the Tab order, when nothing in the modal takes it.
		static void FocusOverlay(FrameworkElement overlay)
		{
			overlay.Focusable = true;
			System.Windows.Input.KeyboardNavigation.SetIsTabStop(overlay, false);
			overlay.Focus();
		}

		// Keyboard focus, or logical focus while the window is in the background.
		static bool HasFocusWithin(FrameworkElement layer)
		{
			if (layer.IsKeyboardFocusWithin)
				return true;
			var scope = System.Windows.Input.FocusManager.GetFocusScope(layer);
			return scope is not null &&
				System.Windows.Input.FocusManager.GetFocusedElement(scope) is UIElement { IsVisible: true, IsEnabled: true, Focusable: true } focused &&
				IsWithin(focused, layer);
		}

		// A background window's remembered focus is only ever cleared, never set: setting it can give the
		// element keyboard focus (FocusManager does when nothing holds it, and GotFocus handlers such as an
		// editable ComboBox's call Focus), which would activate the window.
		static void ForgetFocusWhere(WWindow window, Func<DependencyObject, bool> predicate)
		{
			if (System.Windows.Input.FocusManager.GetFocusedElement(window) is DependencyObject focused && predicate(focused))
				System.Windows.Input.FocusManager.SetFocusedElement(window, null);
		}

		static void ForgetCoveredFocus(ModalContext ctx, WWindow window)
			=> ForgetFocusWhere(window, focused => IsCovered(ctx, focused));

		// Runs once when the window next activates; a newer request replaces a pending one.
		static void WhenActivated(ModalContext ctx, WWindow window, Action action)
		{
			if (ctx.PendingActivation is { } pending)
				window.Activated -= pending;
			EventHandler? handler = null;
			handler = (_, _) =>
			{
				window.Activated -= handler;
				if (ReferenceEquals(ctx.PendingActivation, handler))
					ctx.PendingActivation = null;
				action();
			};
			ctx.PendingActivation = handler;
			window.Activated += handler;
		}

		static bool CanRestore(ModalContext ctx, WWindow window, UIElement element)
			=> element.IsVisible && element.Focusable && element.IsEnabled &&
				ReferenceEquals(WWindow.GetWindow(element), window) && !IsCovered(ctx, element);

		// Returns true when focus went back to the earlier element, or will once the window activates.
		static bool RestoreFocus(ModalContext ctx, WWindow window, IInputElement? previous)
		{
			if (previous is not UIElement element || !CanRestore(ctx, window, element))
				return false;
			if (window.IsActive)
			{
				if (!element.Focus())
					return false;
				FocusTracker.Reconcile(element);
				return true;
			}
			// Focusing in a background window would activate it; restore once it activates.
			WhenActivated(ctx, window, () =>
			{
				if (CanRestore(ctx, window, element))
				{
					if (element.Focus())
						FocusTracker.Reconcile(element);
				}
				else if (ctx.Stack.Count > 0)
				{
					var top = ctx.Stack[^1].Overlay;
					FocusFirst(ctx, top);
					// Activation can still restore the window's earlier keyboard focus afterwards.
					top.Dispatcher.BeginInvoke(new Action(() => FocusFirst(ctx, top)), System.Windows.Threading.DispatcherPriority.Input);
				}
			});
			return true;
		}

		// Moves focus out of removed modals when it could not go back to the earlier element:
		// into the modal now on top, otherwise nowhere (keyboard focus only if this window holds it).
		static void LeaveRemovedModals(ModalContext ctx, WWindow window, IReadOnlyList<FrameworkElement> overlays, bool topRemoved, bool restored)
		{
			// In a background window the removed modal may only have been waiting for activation to take
			// focus, so the revealed modal takes over that request; a pending restore stays when the top is unchanged.
			if (!restored && ctx.Stack.Count > 0 && ((topRemoved && !window.IsActive) || overlays.Any(HasFocusWithin)))
				FocusFirst(ctx, ctx.Stack[^1].Overlay);
			if (overlays.Any(overlay => overlay.IsKeyboardFocusWithin))
				System.Windows.Input.Keyboard.ClearFocus();
			ForgetFocusWhere(window, focused => overlays.Any(overlay => IsWithin(focused, overlay)));
		}
		/// <summary>
		/// Pop the top modal page from the active window with optional animation.
		/// </summary>
		public static void PopModal(bool animated = true) => PopModal(null, animated);

		/// <summary>
		/// Pop the top modal page from a specific window with optional animation.
		/// </summary>
		public static void PopModal(WWindow? window, bool animated = true) => PopModal(window, null, animated);

		/// <summary>
		/// Remove <paramref name="page"/> (or the top modal when null) from a window's modal stack.
		/// </summary>
		public static void PopModal(WWindow? window, IView? page, bool animated = true)
			=> _ = PopModalAsync(window, page, animated);

		/// <summary>
		/// Remove a modal and complete once its overlay has left the visual tree.
		/// </summary>
		internal static System.Threading.Tasks.Task PopModalAsync(WWindow? window, IView? page, bool animated)
		{
			window = ResolveWindow(window);
			if (window == null) return System.Threading.Tasks.Task.CompletedTask;

			var ctx = GetContext(window);
			if (ctx == null || ctx.Stack.Count == 0) return System.Threading.Tasks.Task.CompletedTask;

			var index = page == null
				? ctx.Stack.Count - 1
				: ctx.Stack.FindLastIndex(entry => ReferenceEquals(entry.Page, page));
			if (index < 0) return System.Threading.Tasks.Task.CompletedTask;

			var (_, overlay, previousFocus, _) = ctx.Stack[index];
			var wasTop = index == ctx.Stack.Count - 1;
			ctx.Stack.RemoveAt(index);
			UpdateInteractivity(ctx);
			if (wasTop)
				LeaveRemovedModals(ctx, window, new[] { overlay }, topRemoved: true, RestoreFocus(ctx, window, previousFocus));

			if (animated && wasTop)
			{
				// The outgoing modal stays above the revealed layer while it fades; disabling it
				// keeps clicks from reaching either the closing modal or the page underneath.
				var removed = new System.Threading.Tasks.TaskCompletionSource();
				ctx.Closing.Add(overlay);
				overlay.IsEnabled = false;
				var fadeOut = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(200));
				fadeOut.Completed += (s, e) =>
				{
					RemoveOverlay(ctx, overlay);
					removed.TrySetResult();
				};
				overlay.BeginAnimation(UIElement.OpacityProperty, fadeOut);
				return removed.Task;
			}

			RemoveOverlay(ctx, overlay);
			return System.Threading.Tasks.Task.CompletedTask;
		}

		/// <summary>
		/// Take down the overlay of a push that threw after presenting it. App callbacks raised while the page
		/// underneath is revealed and refocused may throw too; the overlay is removed and the remaining layers
		/// updated regardless, and the first such exception is rethrown.
		/// </summary>
		internal static void DiscardFailedPush(WWindow window, IView page)
		{
			var ctx = GetContext(window);
			var index = ctx?.Stack.FindLastIndex(entry => ReferenceEquals(entry.Page, page)) ?? -1;
			if (ctx == null || index < 0) return;

			var (_, overlay, previousFocus, _) = ctx.Stack[index];
			var wasTop = index == ctx.Stack.Count - 1;
			ctx.Stack.RemoveAt(index);
			System.Runtime.ExceptionServices.ExceptionDispatchInfo? failure = null;
			// A visibility callback that throws interrupts the pass after its layer has already changed, so it
			// isn't raised again; every retry gets at least one layer further.
			for (var attempt = 0; attempt <= ctx.Stack.Count + 1; attempt++)
			{
				try
				{
					UpdateInteractivity(ctx);
					break;
				}
				catch (Exception ex)
				{
					failure ??= System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex);
				}
			}
			try
			{
				if (wasTop)
					LeaveRemovedModals(ctx, window, new[] { overlay }, topRemoved: true, RestoreFocus(ctx, window, previousFocus));
			}
			catch (Exception ex) when (failure == null)
			{
				failure = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex);
			}
			catch
			{
			}
			finally
			{
				RemoveOverlay(ctx, overlay);
			}
			failure?.Throw();
		}

		/// <summary>
		/// Remove every modal overlay from a window.
		/// </summary>
		public static void ClearModals(WWindow? window)
		{
			window = ResolveWindow(window);
			if (window == null) return;

			var ctx = GetContext(window);
			if (ctx == null) return;

			foreach (var entry in ctx.Stack)
				RemoveOverlay(ctx, entry.Overlay);
			foreach (var closing in ctx.Closing.ToArray())
				RemoveOverlay(ctx, closing);
			ctx.Stack.Clear();
			UpdateInteractivity(ctx);
		}

		/// <summary>
		/// Remove overlays for pages that are no longer on the window's logical modal stack.
		/// </summary>
		internal static void RetainOnly(WWindow window, IReadOnlyCollection<IView> logicalStack)
		{
			var ctx = GetContext(window);
			if (ctx == null || ctx.Stack.Count == 0) return;

			var stale = ctx.Stack.Where(entry => !logicalStack.Any(page => ReferenceEquals(page, entry.Page))).ToList();
			if (stale.Count == 0) return;

			var topRemoved = ReferenceEquals(stale[^1].Overlay, ctx.Stack[^1].Overlay);
			var restoreTo = topRemoved ? ctx.Stack.First(entry => stale.Contains(entry)).PreviousFocus : null;
			foreach (var entry in stale)
				ctx.Stack.Remove(entry);
			UpdateInteractivity(ctx);
			LeaveRemovedModals(ctx, window, stale.Select(entry => entry.Overlay).ToList(), topRemoved, topRemoved && RestoreFocus(ctx, window, restoreTo));
			foreach (var entry in stale)
				RemoveOverlay(ctx, entry.Overlay);
		}

		static void RemoveOverlay(ModalContext ctx, FrameworkElement overlay)
		{
			ctx.Closing.Remove(overlay);
			ctx.OverlayHost.Children.Remove(overlay);
			if (overlay is WGrid grid)
				grid.Children.Clear();
		}

		/// <summary>
		/// True if any modal pages are currently shown on the active window.
		/// </summary>
		public static bool HasModals => HasModalsOn(null);

		/// <summary>
		/// Number of modals on the active window.
		/// </summary>
		public static int ModalCount => ModalCountOn(null);

		public static bool HasModalsOn(WWindow? window)
		{
			window = ResolveWindow(window);
			return window != null && (GetContext(window)?.Stack.Count ?? 0) > 0;
		}

		public static int ModalCountOn(WWindow? window)
		{
			window = ResolveWindow(window);
			return window == null ? 0 : (GetContext(window)?.Stack.Count ?? 0);
		}
	}

	/// <summary>
	/// Provides animated page transitions for NavigationPage push/pop.
	/// </summary>
	public static class PageTransitionHelper
	{
		public static void AnimatePageIn(FrameworkElement element, bool fromRight = true)
		{
			if (element == null) return;

			element.Opacity = 0;
			var translate = new TranslateTransform(fromRight ? 100 : -100, 0);
			element.RenderTransform = translate;

			var fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(250))
			{
				EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
			};
			element.BeginAnimation(UIElement.OpacityProperty, fadeIn);

			var slideIn = new DoubleAnimation(fromRight ? 100 : -100, 0, TimeSpan.FromMilliseconds(300))
			{
				EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
			};
			translate.BeginAnimation(TranslateTransform.XProperty, slideIn);
		}

		public static void AnimatePageOut(FrameworkElement element, bool toLeft = true, Action? onComplete = null)
		{
			if (element == null) { onComplete?.Invoke(); return; }

			var fadeOut = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(200));
			fadeOut.Completed += (s, e) => onComplete?.Invoke();
			element.BeginAnimation(UIElement.OpacityProperty, fadeOut);

			var translate = element.RenderTransform as TranslateTransform ?? new TranslateTransform();
			element.RenderTransform = translate;
			var slideOut = new DoubleAnimation(0, toLeft ? -100 : 100, TimeSpan.FromMilliseconds(250));
			translate.BeginAnimation(TranslateTransform.XProperty, slideOut);
		}
	}
}

