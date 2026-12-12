#nullable enable
using System;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;

namespace Microsoft.Maui.Platforms.Windows.WPF
{
	/// <summary>
	/// Keeps <see cref="IView.IsFocused"/> in sync with WPF logical focus and implements the
	/// <see cref="IView.Focus"/>/<see cref="IView.Unfocus"/> commands for every handler.
	/// </summary>
	/// <remarks>
	/// A focused WPF element is owned by the view of the nearest registered platform element at
	/// or above it, so composite controls (SearchBar's Grid, DatePicker's inner text box, Picker's
	/// drop-down items) report focus on their own view rather than on an unmapped template part.
	/// Logical focus is used instead of keyboard focus so deactivating the window does not raise
	/// <c>Unfocused</c>, matching WinUI. WPF keeps one logical focus per focus scope; to match
	/// WinUI's single focused element per window, a view gaining focus unfocuses any other view
	/// still marked focused in the same window. Elements in a separate popup window (for example a
	/// ContextMenu) have their own root, so the view that opened them stays focused meanwhile.
	/// </remarks>
	internal static class FocusTracker
	{
		/// <summary>
		/// A platform element's owning handler. A disconnected handler leaves a tombstone (null
		/// <see cref="Handler"/>) so focus on its stale element is not attributed to an ancestor view.
		/// </summary>
		sealed class Registration
		{
			public IViewHandler? Handler;
		}

		static readonly ConditionalWeakTable<DependencyObject, Registration> s_owners = new();
		static readonly ConditionalWeakTable<IViewHandler, WeakReference<IView>> s_boundViews = new();
		static readonly object s_initLock = new();
		static bool s_classHandlersRegistered;

		internal static void EnsureClassHandlers()
		{
			lock (s_initLock)
			{
				if (s_classHandlersRegistered)
					return;

				EventManager.RegisterClassHandler(typeof(UIElement), UIElement.GotFocusEvent, new RoutedEventHandler(OnGotFocus), true);
				EventManager.RegisterClassHandler(typeof(UIElement), UIElement.LostFocusEvent, new RoutedEventHandler(OnLostFocus), true);
				EventManager.RegisterClassHandler(typeof(UIElement), System.Windows.Input.Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(OnGotKeyboardFocus), true);
				EventManager.RegisterClassHandler(typeof(UIElement), System.Windows.Input.Keyboard.LostKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(OnLostKeyboardFocus), true);
				s_classHandlersRegistered = true;
			}
		}

		/// <summary>Associates the handler's platform view with the handler.</summary>
		internal static void Register(IViewHandler handler)
		{
			if (handler.PlatformView is DependencyObject element)
				Register(element, handler);
		}

		/// <summary>
		/// Associates an additional platform element with a handler, for elements that are not
		/// descendants of the handler's platform view (e.g. Entry's sibling PasswordBox).
		/// </summary>
		internal static void Register(DependencyObject element, IViewHandler handler)
		{
			EnsureClassHandlers();

			if (s_owners.TryGetValue(element, out var registration))
			{
				registration.Handler = handler;
				return;
			}

			if (element is FrameworkElement fe)
				fe.Unloaded += OnUnloaded;
			s_owners.Add(element, new Registration { Handler = handler });
		}

		/// <summary>
		/// Detaches <paramref name="element"/> from <paramref name="handler"/> when the handler lets go
		/// of it. Does nothing if another handler has already claimed the element.
		/// </summary>
		internal static void Unregister(DependencyObject? element, IViewHandler handler)
		{
			if (element != null && s_owners.TryGetValue(element, out var registration) && ReferenceEquals(registration.Handler, handler))
				registration.Handler = null;
		}

		/// <summary>
		/// Brings <see cref="IView.IsFocused"/> in line with native focus when a handler starts
		/// showing a view, e.g. when a platform view that already has focus is rebound to another
		/// view. The update is posted so focus callbacks never run in the middle of a mapping pass.
		/// </summary>
		internal static void Synchronize(IViewHandler handler)
		{
			var current = handler.VirtualView as IView;
			IView? previous = null;
			if (s_boundViews.TryGetValue(handler, out var weak))
				weak.TryGetTarget(out previous);
			if (current != null)
				s_boundViews.AddOrUpdate(handler, new WeakReference<IView>(current));
			if (handler.PlatformView is not DispatcherObject platformView)
				return;

			var stalePrevious = previous != null && !ReferenceEquals(previous, current) && previous.IsFocused;
			var mismatch = current != null && current.IsFocused != OwnsFocus(current, (DependencyObject)platformView);
			if (!stalePrevious && !mismatch)
				return;

			platformView.Dispatcher.BeginInvoke(new Action(() =>
			{
				// The previous view no longer has this platform view; it keeps focus only if it has
				// since been realized elsewhere and owns focus there.
				if (previous != null && !ReferenceEquals(previous, handler.VirtualView) && previous.IsFocused &&
					!(previous.Handler is IViewHandler previousHandler && previousHandler.PlatformView is DependencyObject previousElement && OwnsFocus(previous, previousElement)))
				{
					ClearFocused(previous, (DependencyObject)platformView);
				}

				if (current != null && ReferenceEquals(handler.VirtualView, current) && ReferenceEquals(current.Handler, handler) &&
					handler.PlatformView is DependencyObject element)
				{
					var owns = OwnsFocus(current, element) && !ModalNavigationManager.IsCoveredByModal(element);
					if (current.IsFocused != owns)
						current.IsFocused = owns;
					if (owns)
						Track(current);
				}
			}));
		}

		/// <summary>
		/// Returns the view that owns <paramref name="element"/> for focus purposes: the view of the
		/// nearest registered element at or above it, if that registration is still live.
		/// </summary>
		internal static IView? FindOwner(DependencyObject? element)
		{
			// Bounded walk in case of an unexpected parent cycle.
			for (int depth = 0; element != null && depth < 256; depth++)
			{
				if (s_owners.TryGetValue(element, out var registration))
					return GetLiveView(registration);

				element = GetParent(element);
			}

			return null;
		}

		static IView? GetLiveView(Registration registration) =>
			registration.Handler is IViewHandler handler &&
			handler.VirtualView is IView view &&
			ReferenceEquals(view.Handler, handler) ? view : null;

		/// <summary>
		/// Whether <paramref name="element"/> is in a window (shown or not) or another presentation
		/// source. Focus inside a detached subtree does not count, as on WinUI.
		/// </summary>
		static bool IsConnected(DependencyObject element)
		{
			if (PresentationSource.FromDependencyObject(element) != null)
				return true;

			var current = element;
			for (int depth = 0; depth < 256; depth++)
			{
				var parent = GetParent(current);
				if (parent == null)
					return current is System.Windows.Window;
				current = parent;
			}

			return false;
		}

		static DependencyObject? GetParent(DependencyObject element)
		{
			// Prefer the logical parent so popup content (e.g. ComboBox items) resolves back to the
			// control that opened it; fall back to the visual tree and finally the templated parent.
			if (element is FrameworkElement fe)
			{
				if (fe.Parent != null)
					return fe.Parent;
				var visualParent = GetVisualParent(fe);
				return visualParent ?? fe.TemplatedParent;
			}

			if (element is FrameworkContentElement fce)
				return fce.Parent ?? fce.TemplatedParent;

			return GetVisualParent(element) ?? LogicalTreeHelper.GetParent(element);
		}

		static DependencyObject? GetVisualParent(DependencyObject element) =>
			element is Visual or Visual3D ? VisualTreeHelper.GetParent(element) : null;

		static void OnGotFocus(object sender, RoutedEventArgs e)
		{
			if (!ReferenceEquals(sender, e.OriginalSource) || sender is not DependencyObject element)
				return;

			var owner = FindOwner(element);
			if (owner?.IsFocused == true || !IsConnected(element))
				return;

			// A LostFocus/Unfocused handler can redirect focus before WPF raises GotFocus for the
			// original target, so that GotFocus arrives after the element has already lost focus.
			var scope = FocusManager.GetFocusScope(element);
			if (scope != null && !ReferenceEquals(FocusManager.GetFocusedElement(scope), element))
				return;

			SetFocused(owner, element);
		}

		/// <summary>
		/// Keyboard focus returning to an element that already has logical focus in its own (nested)
		/// focus scope raises no GotFocus. Checked after the focus change settles, so the ordinary
		/// GotFocus/LostFocus path always runs first.
		/// </summary>
		static void OnGotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
		{
			if (!ReferenceEquals(sender, e.OriginalSource) || sender is not UIElement element)
				return;

			// The transfer is accepted at this point; when logical focus already points here
			// (FocusManager.SetFocusedElement, a return to a nested scope, or a part that is its own
			// scope) settle now, so deactivating the window before the dispatcher drains cannot lose it.
			TrySetKeyboardFocused(element);
			element.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => TrySetKeyboardFocused(element)));
		}

		static void TrySetKeyboardFocused(UIElement element)
		{
			if (!element.IsKeyboardFocused || !IsConnected(element))
				return;
			var owner = FindOwner(element);
			if (owner?.IsFocused == true || !HoldsLogicalFocus(element))
				return;

			// A null owner still clears the stale MAUI owner (keyboard returning to a native element).
			SetFocused(owner, element);
		}

		/// <summary>
		/// Re-publishes focus for an element that was just focused natively. WPF raises no focus
		/// events when the element already had keyboard focus (e.g. a modal popped from the covered
		/// view's own Unfocused handler before keyboard focus moved), so IsFocused must be settled here.
		/// </summary>
		internal static void Reconcile(UIElement element) => TrySetKeyboardFocused(element);

		/// <summary>
		/// Whether <paramref name="element"/> is the logical focus of its scope. WPF never records an
		/// element that is itself a focus scope as its own FocusedElement, so a keyboard-focused scope
		/// counts as holding it.
		/// </summary>
		static bool HoldsLogicalFocus(DependencyObject element)
		{
			var scope = FocusManager.GetFocusScope(element);
			if (scope == null)
				return false;
			var logical = FocusManager.GetFocusedElement(scope);
			if (ReferenceEquals(logical, element))
				return true;
			return logical == null && ReferenceEquals(scope, element) && element is UIElement { IsKeyboardFocused: true };
		}

		static readonly System.Collections.Generic.List<WeakReference<IView>> s_focusedViews = new();
		static readonly ConditionalWeakTable<DependencyObject, System.Runtime.CompilerServices.StrongBox<int>> s_generations = new();
		// Per window root: the view whose Focused is deferred until a queued Unfocused has been raised.
		// Each request is a distinct instance, so a superseded callback cannot consume a newer one.
		static readonly ConditionalWeakTable<DependencyObject, PendingFocus> s_pending = new();
		// Per window root: views whose IsFocused=false write MAUI has queued (made from within that
		// view's own Focused/Unfocused callback). Focused is not raised for another view until it applies.
		static readonly ConditionalWeakTable<DependencyObject, System.Collections.Generic.List<Barrier>> s_barriers = new();

		sealed class PendingFocus(IView owner, DependencyObject element)
		{
			public readonly WeakReference<IView> Owner = new(owner);
			public readonly DependencyObject Element = element;
		}

		sealed class Barrier(IView view, bool releasedByEvent)
		{
			public readonly WeakReference<IView> View = new(view);
			// Unsubscribes and releases a handler-released barrier whose write threw before its handler ran.
			public Action? Drop;
			// When true, only the release event (Unfocused) ends the barrier, not the property value.
			public readonly bool ReleasedByEvent = releasedByEvent;

			public bool IsActive =>
				View.TryGetTarget(out var target) && (ReleasedByEvent || target.IsFocused);
		}

		static bool IsPending(IView view, DependencyObject root) =>
			s_pending.TryGetValue(root, out var pending) && pending.Owner.TryGetTarget(out var target) && ReferenceEquals(target, view);

		static bool TakePending(DependencyObject root, IView view)
		{
			if (!IsPending(view, root))
				return false;
			s_pending.Remove(root);
			return true;
		}

		static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IView, WeakReference<DependencyObject>> s_focusRoots = new();

		static bool HasBarrier(DependencyObject root)
		{
			if (!s_barriers.TryGetValue(root, out var barriers))
				return false;
			lock (barriers)
			{
				barriers.RemoveAll(static barrier => !barrier.IsActive);
				return barriers.Count > 0;
			}
		}

		/// <summary>
		/// Holds back publication in <paramref name="root"/> until <paramref name="view"/>'s (possibly
		/// queued) IsFocused=false has applied, so that a pending request is published after its Unfocused
		/// event, even if its handler is disconnected meanwhile.
		/// </summary>
		static void AddBarrier(DependencyObject root, IView view, System.Windows.Threading.Dispatcher dispatcher)
		{
			var visualElement = view as Microsoft.Maui.Controls.VisualElement;
			var barrier = new Barrier(view, releasedByEvent: visualElement != null);
			var barriers = s_barriers.GetValue(root, static _ => new());
			lock (barriers)
			{
				foreach (var existing in barriers)
				{
					if (existing.View.TryGetTarget(out var target) && ReferenceEquals(target, view))
						return;
				}
				barriers.Add(barrier);
			}

			var released = false;
			void Release()
			{
				if (released)
					return;
				released = true;
				lock (barriers)
					barriers.Remove(barrier);
				dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(() => PublishPending(root)));
			}

			if (visualElement != null)
			{
				// PropertyChanged for IsFocused fires before Unfocused, so a request made from an app's
				// PropertyChanged subscriber (subscribed before this one-shot handler, so invoked earlier)
				// must wait. Releasing here, rather than from Unfocused, keeps a request made from an
				// app's Unfocused handler synchronous: Unfocused is already being raised by then. A
				// stored request is published by the Send post, after the write's Unfocused has run.
				// The sender is used instead of capturing the view, so Drop (held by the root's barrier
				// list) doesn't keep the view alive.
				System.ComponentModel.PropertyChangedEventHandler? changed = null;
				changed = (sender, e) =>
				{
					var element = (Microsoft.Maui.Controls.VisualElement)sender!;
					if (e.PropertyName != nameof(IView.IsFocused) || element.IsFocused)
						return;
					element.PropertyChanged -= changed;
					Release();
				};
				visualElement.PropertyChanged += changed;
				barrier.Drop = CreateDrop(visualElement, changed, Release);
				return;
			}

			if (view is not System.ComponentModel.INotifyPropertyChanged notifier)
			{
				dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => PublishPending(root)));
				return;
			}

			System.ComponentModel.PropertyChangedEventHandler? handler = null;
			handler = (_, e) =>
			{
				if (e.PropertyName != nameof(IView.IsFocused))
					return;
				notifier.PropertyChanged -= handler;
				Release();
			};
			notifier.PropertyChanged += handler;
		}

		static Action CreateDrop(Microsoft.Maui.Controls.VisualElement view, System.ComponentModel.PropertyChangedEventHandler handler, Action release)
		{
			var weakView = new WeakReference<Microsoft.Maui.Controls.VisualElement>(view);
			var weakHandler = new WeakReference<System.ComponentModel.PropertyChangedEventHandler>(handler);
			return () =>
			{
				if (weakView.TryGetTarget(out var target) && weakHandler.TryGetTarget(out var changed))
					target.PropertyChanged -= changed;
				release();
			};
		}

		/// <summary>
		/// Drops handler-released barriers in <paramref name="root"/> for views matching
		/// <paramref name="match"/>. Used when an IsFocused write threw: an app subscriber that threw ahead
		/// of the one-shot handler must not block publication in the window for good.
		/// </summary>
		static void DropBarriers(DependencyObject root, Func<IView, bool> match)
		{
			if (!s_barriers.TryGetValue(root, out var barriers))
				return;
			System.Collections.Generic.List<Action>? drops = null;
			lock (barriers)
			{
				foreach (var barrier in barriers)
				{
					if (barrier.Drop != null && barrier.View.TryGetTarget(out var target) && match(target))
						(drops ??= new()).Add(barrier.Drop);
				}
			}

			if (drops != null)
			{
				foreach (var drop in drops)
					drop();
			}
		}

		/// <summary>
		/// Sets <paramref name="view"/>.IsFocused to false while holding back Focused for any other view
		/// in the same window until this view's Unfocused has been raised.
		/// </summary>
		internal static void ClearFocused(IView view, DependencyObject? element)
		{
			if (!view.IsFocused)
				return;
			if (element == null)
			{
				view.IsFocused = false;
				return;
			}

			// An element already removed from the tree (Unloaded, disconnect) no longer reaches its window;
			// the barrier must hold in the window where the view was focused.
			var root = !IsConnected(element) && s_focusRoots.TryGetValue(view, out var recorded) && recorded.TryGetTarget(out var focusRoot)
				? focusRoot
				: GetRoot(element);
			// Registered before the write: PropertyChanged subscribers run before Unfocused even when
			// the write applies synchronously, and must not publish another view yet.
			if (view is Microsoft.Maui.Controls.VisualElement)
				AddBarrier(root, view, element.Dispatcher);
			try
			{
				view.IsFocused = false;
			}
			catch
			{
				DropBarriers(root, v => ReferenceEquals(v, view));
				throw;
			}
			// MAUI queues this write when it is made from that view's own Focused/Unfocused callback;
			// it applies once that setter returns.
			if (view.IsFocused && view is not Microsoft.Maui.Controls.VisualElement)
				AddBarrier(root, view, element.Dispatcher);
		}

		static void PublishPending(DependencyObject root)
		{
			if (!s_pending.TryGetValue(root, out var pending) || !pending.Owner.TryGetTarget(out var owner))
				return;
			// Another barrier still holds; its own write publishes this request.
			if (HasBarrier(root))
				return;
			s_pending.Remove(root);
			SetFocused(owner, pending.Element);
		}

		/// <summary>Counts focus transitions per window root, so a re-entrant move can be detected.</summary>
		static System.Runtime.CompilerServices.StrongBox<int> GetGeneration(DependencyObject root) =>
			s_generations.GetValue(root, static _ => new System.Runtime.CompilerServices.StrongBox<int>());

		/// <summary>
		/// Marks <paramref name="owner"/> focused. WPF keeps one logical focus per focus scope, but a
		/// window has a single focused view on WinUI, so any other view still marked focused in the
		/// same window (left behind in another focus scope) is unfocused first.
		/// </summary>
		static void SetFocused(IView? owner, DependencyObject element)
		{
			var root = GetRoot(element);
			// Logical focus can move into another scope while the keyboard transfer is rejected
			// (PreviewGotKeyboardFocus); the view still holding keyboard focus keeps IsFocused.
			if (KeyboardHeldElsewhere(element, root, owner))
				return;
			if (owner != null && ModalNavigationManager.IsCoveredByModal(element))
				return;
			var counter = GetGeneration(root);
			var generation = ++counter.Value;
			// This request supersedes one still waiting for a queued Unfocused.
			s_pending.Remove(root);
			System.Collections.Generic.List<IView>? stale = null;
			lock (s_focusedViews)
			{
				for (int i = s_focusedViews.Count - 1; i >= 0; i--)
				{
					if (!s_focusedViews[i].TryGetTarget(out var other) || !other.IsFocused || ReferenceEquals(other, owner))
					{
						s_focusedViews.RemoveAt(i);
						continue;
					}

					if (other.Handler is IViewHandler otherHandler && otherHandler.PlatformView is DependencyObject otherElement &&
						otherElement.Dispatcher == element.Dispatcher && ReferenceEquals(GetRoot(otherElement), root))
					{
						s_focusedViews.RemoveAt(i);
						(stale ??= new()).Add(other);
					}
				}
			}

			// Raised outside the loop: Unfocused callbacks may re-enter and change the list.
			if (stale != null)
			{
				foreach (var other in stale)
					ClearFocused(other, element);
			}

			// Publish this owner only after any queued Unfocused, so Unfocused precedes Focused and no
			// callback observes two focused views.
			if (owner != null && generation == counter.Value && HasBarrier(root))
			{
				s_pending.AddOrUpdate(root, new PendingFocus(owner, element));
				return;
			}

			// An Unfocused callback above may have moved focus elsewhere, possibly into another focus
			// scope where this element keeps its logical focus; that newer move wins.
			if (generation != counter.Value || !IsConnected(element) || !ReferenceEquals(FindOwner(element), owner))
				return;
			if (FocusManager.GetFocusScope(element) != null && !HoldsLogicalFocus(element))
				return;
			// Keyboard focus moved on within this window (e.g. to a non-MAUI element) meanwhile.
			if (KeyboardHeldElsewhere(element, root, owner))
				return;

			if (owner == null)
				return;
			// An Unfocused callback above may have pushed a modal over this element.
			if (ModalNavigationManager.IsCoveredByModal(element))
				return;
			// Tracked before Focused is raised, so a transfer from a Focused handler can retire it.
			Track(owner);
			s_focusRoots.AddOrUpdate(owner, new WeakReference<DependencyObject>(root));
			if (owner.IsFocused)
				return;
			try
			{
				owner.IsFocused = true;
			}
			catch
			{
				// A clear of this view requested from its own Focused callback is queued and applies inside
				// this setter. If the callback or that queued write threw, the clear may never run (or ran
				// without its one-shot handler), so drop this view's barriers whatever IsFocused reads. If
				// the callback threw, MAUI leaves this view's setter marked as being set and it keeps reading
				// focused. This only unblocks the window for other views: if that stuck view is focused
				// again, its next clear queues forever and can stall focus publication in its window.
				DropBarriers(root, v => ReferenceEquals(v, owner));
				throw;
			}
		}

		/// <summary>
		/// Unfocuses the views in <paramref name="anchor"/>'s window whose element matches
		/// <paramref name="predicate"/>, without touching WPF focus.
		/// </summary>
		internal static void UnfocusWhere(DependencyObject anchor, Func<DependencyObject, bool> predicate)
		{
			var root = GetRoot(anchor);
			if (s_pending.TryGetValue(root, out var pending) && predicate(pending.Element))
				s_pending.Remove(root);

			System.Collections.Generic.List<(IView View, DependencyObject Element)>? matches = null;
			lock (s_focusedViews)
			{
				foreach (var weak in s_focusedViews)
				{
					if (weak.TryGetTarget(out var view) && view.IsFocused && view.Handler is IViewHandler handler &&
						handler.PlatformView is DependencyObject element && element.Dispatcher == anchor.Dispatcher &&
						ReferenceEquals(GetRoot(element), root) && predicate(element))
					{
						(matches ??= new()).Add((view, element));
					}
				}
			}

			// Raised outside the lock: Unfocused callbacks may re-enter.
			if (matches != null)
			{
				foreach (var (view, element) in matches)
				{
					if (view.IsFocused)
						ClearFocused(view, element);
				}
			}
		}

		static bool KeyboardHeldElsewhere(DependencyObject element, DependencyObject root, IView? owner) =>
			System.Windows.Input.Keyboard.FocusedElement is DependencyObject keyboardFocus && !ReferenceEquals(keyboardFocus, element) &&
			ReferenceEquals(GetRoot(keyboardFocus), root) && !ReferenceEquals(FindOwner(keyboardFocus), owner);

		static void Track(IView view)
		{
			lock (s_focusedViews)
			{
				foreach (var weak in s_focusedViews)
				{
					if (weak.TryGetTarget(out var existing) && ReferenceEquals(existing, view))
						return;
				}

				s_focusedViews.Add(new WeakReference<IView>(view));
			}
		}

		static DependencyObject GetRoot(DependencyObject element)
		{
			var current = element;
			for (int depth = 0; depth < 256; depth++)
			{
				var parent = GetParent(current);
				if (parent == null)
					break;
				current = parent;
			}

			return current;
		}

		static void OnLostFocus(object sender, RoutedEventArgs e)
		{
			if (!ReferenceEquals(sender, e.OriginalSource) || sender is not DependencyObject element)
				return;

			var owner = FindOwner(element);
			if (owner == null || !owner.IsFocused)
				return;

			// WPF updates the scope's FocusedElement before raising LostFocus, so focus moving
			// between parts of the same control (DatePicker -> its text box) is not an unfocus.
			var scope = FocusManager.GetFocusScope(element);
			var newFocus = scope != null ? FocusManager.GetFocusedElement(scope) as DependencyObject : null;
			if (newFocus != null && ReferenceEquals(FindOwner(newFocus), owner))
				return;

			// FocusManager.SetFocusedElement raises LostFocus before it moves keyboard focus, and that
			// move can still be rejected (PreviewGotKeyboardFocus). An accepted move is completed by
			// OnLostKeyboardFocus; a rejected one leaves the view focused.
			if (System.Windows.Input.Keyboard.FocusedElement is DependencyObject keyboardFocus && ReferenceEquals(FindOwner(keyboardFocus), owner))
				return;

			ClearFocused(owner, element);
		}

		/// <summary>
		/// Completes a logical focus move that OnLostFocus left pending: the keyboard transfer was
		/// accepted, so it is settled synchronously, before FocusManager.SetFocusedElement returns.
		/// </summary>
		static void OnLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
		{
			if (!ReferenceEquals(sender, e.OriginalSource) || sender is not DependencyObject element)
				return;

			var owner = FindOwner(element);
			if (owner == null || !owner.IsFocused)
				return;
			// Only an accepted transfer to another element in the same window is evidence of a move;
			// keyboard focus clearing or leaving the window (deactivation, popups) keeps IsFocused.
			if (e.NewFocus is not DependencyObject next || ReferenceEquals(FindOwner(next), owner) || !ReferenceEquals(GetRoot(next), GetRoot(element)))
				return;

			var scope = FocusManager.GetFocusScope(element);
			var logical = scope != null ? FocusManager.GetFocusedElement(scope) as DependencyObject : null;
			if (logical == null || ReferenceEquals(FindOwner(logical), owner))
				return;

			ClearFocused(owner, element);
			if (ReferenceEquals(logical, e.NewFocus) && IsConnected(logical) && FindOwner(logical) is { IsFocused: false } logicalOwner)
				SetFocused(logicalOwner, logical);
		}

		static void OnUnloaded(object sender, RoutedEventArgs e)
		{
			if (sender is not FrameworkElement fe || !s_owners.TryGetValue(fe, out var registration))
				return;

			// Mirrors WinUI clearing IsFocused when a focused view leaves the tree. WPF neither
			// raises LostFocus nor moves keyboard focus off the removed element at this point.
			var view = GetLiveView(registration);
			if (view == null || !view.IsFocused || HasFocusElsewhere(view, fe))
				return;

			ClearFocused(view, fe);
		}

		/// <summary>
		/// Whether keyboard focus is on a different, still-connected element owned by the same view,
		/// e.g. Entry's PasswordBox when its collapsed TextBox is unloaded.
		/// </summary>
		static bool HasFocusElsewhere(IView view, FrameworkElement unloaded)
		{
			if (System.Windows.Input.Keyboard.FocusedElement is not DependencyObject focused ||
				ReferenceEquals(focused, unloaded) ||
				(focused is Visual visual && unloaded.IsAncestorOf(visual)))
			{
				return false;
			}

			return (focused is not FrameworkElement focusedElement || focusedElement.IsLoaded) &&
				PresentationSource.FromDependencyObject(focused) != null &&
				ReferenceEquals(FindOwner(focused), view);
		}

		/// <summary>
		/// Moves focus to <paramref name="target"/> (or its first focusable template part) and reports
		/// whether <paramref name="view"/> now owns focus.
		/// </summary>
		internal static bool Focus(IView view, DependencyObject? target)
		{
			if (!view.IsEnabled || target is not UIElement element || !IsConnected(element))
				return false;
			// Covered elements cannot take keyboard focus, but in an inactive window UIElement.Focus()
			// would still hand them the window's empty logical focus.
			if (ModalNavigationManager.IsCoveredByModal(element))
				return false;

			var focusTarget = element.Focusable ? element : FindFocusableDescendant(element, view);
			if (focusTarget == null || !focusTarget.IsEnabled)
				return false;

			// UIElement.Focus() returns false when the window is inactive or when the control
			// forwards focus internally (DatePicker), so judge success by who owns focus afterwards.
			var counter = GetGeneration(GetRoot(element));
			var generation = counter.Value;
			focusTarget.Focus();
			// Without keyboard focus (inactive window) logical focus lands in the target's own scope,
			// which differs from element's when the app made a part a focus scope.
			var targetScope = FocusManager.GetFocusScope(focusTarget);
			var targetLogical = targetScope != null ? FocusManager.GetFocusedElement(targetScope) as DependencyObject : null;
			var ownsTargetScope = targetLogical != null && ReferenceEquals(FindOwner(targetLogical), view);
			if (!OwnsFocus(view, element) && !ownsTargetScope)
				return false;

			// Keyboard focus returning to an element that kept logical focus in its own scope raises no
			// GotFocus; SetFocused validates that this view still won (an Unfocused handler may have
			// redirected focus to another view), so the result matches IsFocused.
			if (!view.IsFocused && generation == counter.Value)
			{
				// Prefer the keyboard-focused leaf: it may sit in a nested scope other than element's.
				if (System.Windows.Input.Keyboard.FocusedElement is DependencyObject leaf && ReferenceEquals(FindOwner(leaf), view))
				{
					SetFocused(view, leaf);
				}
				else if (ownsTargetScope)
				{
					SetFocused(view, targetLogical!);
				}
				else
				{
					var scope = FocusManager.GetFocusScope(element);
					if (scope != null && FocusManager.GetFocusedElement(scope) is DependencyObject logical && ReferenceEquals(FindOwner(logical), view))
						SetFocused(view, logical);
				}
			}

			// Requested from another view's Focused/Unfocused callback: Focused follows once it returns.
			return view.IsFocused || IsPending(view, GetRoot(element));
		}

		internal static bool OwnsFocus(IView view, DependencyObject element)
		{
			if (!IsConnected(element))
				return false;

			if (element is UIElement ue && ue.IsKeyboardFocusWithin && ReferenceEquals(FindOwner(System.Windows.Input.Keyboard.FocusedElement as DependencyObject), view))
				return true;

			var scope = FocusManager.GetFocusScope(element);
			return scope != null && ReferenceEquals(FindOwner(FocusManager.GetFocusedElement(scope) as DependencyObject), view);
		}

		internal static void Unfocus(IView view, DependencyObject? target)
		{
			if (target == null)
				return;

			// Clearing focus raises Unfocused synchronously; if a handler of that event focuses this
			// view again, that newer request wins and the rest of this one is abandoned.
			var root = GetRoot(target);
			TakePending(root, view);
			var counter = GetGeneration(root);
			var generation = counter.Value;
			bool Refocused() => (counter.Value != generation && view.IsFocused) ||
				ReferenceEquals(FindOwner(System.Windows.Input.Keyboard.FocusedElement as DependencyObject), view);

			var scope = FocusManager.GetFocusScope(target);
			if (scope != null && ReferenceEquals(FindOwner(FocusManager.GetFocusedElement(scope) as DependencyObject), view))
			{
				FocusManager.SetFocusedElement(scope, null);
				if (ReferenceEquals(FindOwner(FocusManager.GetFocusedElement(scope) as DependencyObject), view) || (counter.Value != generation && view.IsFocused))
					return;
			}

			if (ReferenceEquals(FindOwner(System.Windows.Input.Keyboard.FocusedElement as DependencyObject), view))
			{
				System.Windows.Input.Keyboard.ClearFocus();
				if (Refocused())
					return;
			}

			// Parts the app made focus scopes keep their own logical focus; clear the ones this view owns.
			var nestedScopes = new System.Collections.Generic.List<DependencyObject>();
			CollectOwnedScopes(target, view, nestedScopes);
			foreach (var nested in nestedScopes)
			{
				if (ReferenceEquals(nested, scope) || !ReferenceEquals(FindOwner(FocusManager.GetFocusedElement(nested) as DependencyObject), view))
					continue;
				FocusManager.SetFocusedElement(nested, null);
				if (ReferenceEquals(FindOwner(FocusManager.GetFocusedElement(nested) as DependencyObject), view) || Refocused())
					return;
			}

			ClearFocused(view, target);
		}

		static void CollectOwnedScopes(DependencyObject element, IView owner, System.Collections.Generic.List<DependencyObject> scopes)
		{
			if (FocusManager.GetIsFocusScope(element))
				scopes.Add(element);
			if (element is not Visual and not Visual3D)
				return;
			int count = VisualTreeHelper.GetChildrenCount(element);
			for (int i = 0; i < count; i++)
			{
				var child = VisualTreeHelper.GetChild(element, i);
				if (s_owners.TryGetValue(child, out var registration) && !ReferenceEquals(GetLiveView(registration), owner))
					continue;
				CollectOwnedScopes(child, owner, scopes);
			}
		}

		/// <summary>
		/// Finds a focusable template part of a composite control. Elements registered to any other
		/// (or a disconnected) handler are skipped so focusing a layout never focuses a child view.
		/// </summary>
		static UIElement? FindFocusableDescendant(DependencyObject parent, IView owner)
		{
			if (parent is FrameworkElement fe)
				fe.ApplyTemplate();

			int count = VisualTreeHelper.GetChildrenCount(parent);
			for (int i = 0; i < count; i++)
			{
				var child = VisualTreeHelper.GetChild(parent, i);
				if (s_owners.TryGetValue(child, out var registration) && !ReferenceEquals(GetLiveView(registration), owner))
					continue;
				if (child is UIElement ue && ue.IsVisible && ue.IsEnabled && ue.Focusable)
					return ue;
				var nested = FindFocusableDescendant(child, owner);
				if (nested != null)
					return nested;
			}

			return null;
		}
	}
}
