#nullable enable
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Internals;
using Microsoft.Maui.Controls.Platform;
using Microsoft.Maui.Graphics;
using MauiPoint = Microsoft.Maui.Graphics.Point;
using WpfPoint = System.Windows.Point;

namespace Microsoft.Maui.Platforms.Windows.WPF;

#if !NET10_0
public sealed class WPFGesturePlatformManagerFactory : IGesturePlatformManagerFactory
{
	public IGesturePlatformManager CreateGesturePlatformManager(IViewHandler handler) =>
		new WPFGesturePlatformManager(handler);
}
#endif

// Shared by both target frameworks: net11 creates it through IGesturePlatformManagerFactory, and net10
// (which has no platform-manager factory) through GestureManager.SetupGestures.
sealed class WPFGesturePlatformManager : IDisposable
#if !NET10_0
	, IGesturePlatformManager
#endif
{
	readonly FrameworkElement? _platformView;
	readonly View? _view;
	readonly List<Action> _detach = [];
	// Press tracking (anchor, movement tolerance, pan totals, double-click distance) is measured
	// against the window root, not the view: a view that moves itself (TranslationX = TotalX, or a
	// layout shift) must not feed back into its own gesture, as WinUI's manipulation deltas do not.
	WpfPoint? _pressPoint;
	ButtonsMask _pressButton;
	int _pressClickCount;
	int _pressTimestamp;
	bool _lastPressWasTap;
	ButtonsMask _lastTapButton;
	int _lastTapTimestamp;
	WpfPoint _lastTapPoint;
	// Cleared once the press moves beyond tap tolerance or a pan is cancelled, even if it returns.
	bool _pressTapEligible;

	// Keyboard.Modifiers reads the physical keyboard; tests substitute it.
	internal static Func<ModifierKeys> CurrentModifiers = static () => System.Windows.Input.Keyboard.Modifiers;
	// Synthetic mouse events report the physical pointer position; tests substitute it.
	internal static Func<MouseEventArgs, IInputElement, WpfPoint> PointerPosition = static (e, relativeTo) => e.GetPosition(relativeTo);

	// Synthetic mouse events read the physical button state; tests substitute it.
	internal static Func<MouseEventArgs, ButtonsMask, MouseButtonState> ButtonState = static (e, button) =>
		button == ButtonsMask.Secondary ? e.RightButton : e.LeftButton;

	WpfPoint TrackingPoint(MouseEventArgs e) =>
		PointerPosition(e, PresentationSource.FromVisual(_platformView!)?.RootVisual as IInputElement ?? _platformView!);
#if !NET10_0
	readonly List<(LongPressGestureRecognizer Recognizer, DispatcherTimer Timer, WpfPoint Start)> _longPresses = [];
#endif
	DataPackage? _dragData;
	int _panId;
	bool _isPanning;
	bool _dragStarted;
	PendingDragLeave? _pendingDragLeave;
	UIElement? _dragRoot;
	bool _dragAttempted;
	bool _longPressCompleted;

	public WPFGesturePlatformManager(IViewHandler handler)
		: this(handler.PlatformView as FrameworkElement, handler.VirtualView as View)
	{
	}

	public WPFGesturePlatformManager(FrameworkElement? platformView, View? view)
	{
		_platformView = platformView;
		_view = view;
		if (_platformView == null || _view == null)
			return;

		EnsureHitTestable(_platformView);
		AttachMouseHandlers();
		AttachDragDropHandlers();
	}

	void AttachMouseHandlers()
	{
		MouseButtonEventHandler down = OnMouseDown;
		MouseEventHandler move = OnMouseMove;
		MouseButtonEventHandler up = OnMouseUp;
		MouseEventHandler enter = OnMouseEnter;
		MouseEventHandler leave = OnMouseLeave;
		MouseWheelEventHandler wheel = OnMouseWheel;
		_platformView!.MouseLeftButtonDown += down;
		_platformView.MouseRightButtonDown += down;
		_platformView.MouseMove += move;
		_platformView.MouseLeftButtonUp += up;
		_platformView.MouseRightButtonUp += up;
		_platformView.MouseEnter += enter;
		_platformView.MouseLeave += leave;
		_platformView.MouseWheel += wheel;
		MouseEventHandler lostCapture = OnLostMouseCapture;
		_platformView.LostMouseCapture += lostCapture;
		_detach.Add(() =>
		{
			_platformView.LostMouseCapture -= lostCapture;
			_platformView.MouseLeftButtonDown -= down;
			_platformView.MouseRightButtonDown -= down;
			_platformView.MouseMove -= move;
			_platformView.MouseLeftButtonUp -= up;
			_platformView.MouseRightButtonUp -= up;
			_platformView.MouseEnter -= enter;
			_platformView.MouseLeave -= leave;
			_platformView.MouseWheel -= wheel;
		});
	}

	static ButtonsMask ToButtonsMask(MouseButton button) =>
		button == MouseButton.Right ? ButtonsMask.Secondary : ButtonsMask.Primary;

	void AttachDragDropHandlers()
	{
		// Only views with a drop recognizer become drop targets; otherwise a child with, say, only a
		// tap recognizer would intercept drops meant for an ancestor. AllowDrop is inherited, so a
		// view without a drop recognizer must keep its original value source rather than pinning a
		// local false that would block a drop-target ancestor.
		var platformView = _platformView!;
		object? previousLocal = null;
		// The manager's value is a binding expression of its own, so a value the app sets while the
		// recognizer is attached (even `true`) is recognized and left in place on removal. Binding
		// rather than assigning also replaces, instead of writing through, an app's two-way binding.
		BindingExpressionBase? owned = null;
		void UpdateAllowDrop()
		{
			if (HasDropRecognizer())
			{
				if (owned is not null)
					return;
				previousLocal = platformView.ReadLocalValue(UIElement.AllowDropProperty);
				owned = BindingOperations.SetBinding(platformView, UIElement.AllowDropProperty,
					new System.Windows.Data.Binding { Source = true, Mode = System.Windows.Data.BindingMode.OneTime });
			}
			else if (owned is not null)
			{
				RestoreAllowDrop();
			}
		}
		void RestoreAllowDrop()
		{
			if (owned is null)
				return;
			var stillOwned = ReferenceEquals(platformView.ReadLocalValue(UIElement.AllowDropProperty), owned);
			owned = null;
			if (!stillOwned)
				return;
			if (previousLocal == DependencyProperty.UnsetValue || previousLocal is null)
				platformView.ClearValue(UIElement.AllowDropProperty);
			else if (previousLocal is BindingExpressionBase expression)
				// A detached binding expression cannot be set again; rebind its binding instead.
				BindingOperations.SetBinding(platformView, UIElement.AllowDropProperty, expression.ParentBindingBase);
			else
				platformView.SetValue(UIElement.AllowDropProperty, previousLocal);
		}
		UpdateAllowDrop();
		System.Collections.Specialized.NotifyCollectionChangedEventHandler changed = (_, _) => UpdateAllowDrop();
		var observable = _view!.GestureRecognizers as System.Collections.Specialized.INotifyCollectionChanged;
		if (observable is not null)
			observable.CollectionChanged += changed;
		DragEventHandler over = OnDragOver;
		DragEventHandler leave = OnDragLeave;
		DragEventHandler drop = OnDrop;
		DragEventHandler previewEnter = OnPreviewDragEnter;
		RoutedEventHandler unloaded = OnDragTargetUnloaded;
		platformView.AddHandler(UIElement.PreviewDragEnterEvent, previewEnter, handledEventsToo: true);
		platformView.Unloaded += unloaded;
		platformView.DragOver += over;
		platformView.DragLeave += leave;
		platformView.Drop += drop;
		_detach.Add(() =>
		{
			_pendingDragLeave = null;
			SetDragRoot(null);
			platformView.RemoveHandler(UIElement.PreviewDragEnterEvent, previewEnter);
			platformView.Unloaded -= unloaded;
			platformView.DragOver -= over;
			platformView.DragLeave -= leave;
			platformView.Drop -= drop;
			if (observable is not null)
				observable.CollectionChanged -= changed;
			RestoreAllowDrop();
		});
	}

	void OnMouseDown(object sender, MouseButtonEventArgs e)
	{
		var button = ToButtonsMask(e.ChangedButton);
		var viewPoint = PointerPosition(e, _platformView!);
		var position = GetPosition(viewPoint);
		var point = TrackingPoint(e);
		foreach (var pointer in Recognizers<PointerGestureRecognizer>())
			if ((pointer.Buttons & button) == button)
				pointer.SendPointerPressed(_view!, position, button: button);

		// A second button pressed while the first is still down is reported to pointer recognizers
		// but does not restart the gesture that is already in progress. A press of the same button
		// is always a new gesture (a drag loop can swallow the release that ended the previous one).
		if (_pressPoint is not null && button != _pressButton && IsPressed(e, _pressButton))
			return;

		ResetPress();
		_pressPoint = point;
		_pressButton = button;
		// WinUI's double tap needs two taps; a click that ended as a pan, drag, swipe or long press
		// does not pair with the next one. WPF's ClickCount cannot decide this: it stays anchored to
		// the first click of its series, including such a rejected press, so the pairing window is
		// measured from the previous tap instead.
		_pressClickCount = _lastPressWasTap && button == ButtonsMask.Primary && _lastTapButton == ButtonsMask.Primary
			&& IsDoubleClick(e.Timestamp, point)
			? _pressClickCount + 1
			: 1;
		_pressTimestamp = e.Timestamp;
		_lastPressWasTap = false;
		_pressTapEligible = true;
		_dragStarted = false;
		_isPanning = false;
		_longPressCompleted = false;

		// Capturing here would redirect the matching mouse-up away from child elements and swallow
		// their taps, so capture is deferred until a pan or drag actually starts.
#if !NET10_0
		if (button != ButtonsMask.Primary)
			return;

		foreach (var longPress in Recognizers<LongPressGestureRecognizer>())
		{
			var start = point;
			var timer = new DispatcherTimer
			{
				Interval = TimeSpan.FromMilliseconds(longPress.MinimumPressDuration),
			};
			timer.Tick += (_, _) =>
			{
				timer.Stop();
				if (!_longPresses.Remove((longPress, timer, start)))
					return;
				var position = GetPosition(viewPoint);
				longPress.SendLongPressing(_view!, GestureStatus.Started, position);
				longPress.SendLongPressed(_view!, position);
				longPress.SendLongPressing(_view!, GestureStatus.Completed, position);
				_longPressCompleted = true;
			};
			_longPresses.Add((longPress, timer, start));
			timer.Start();
		}
#endif
	}

	void OnMouseMove(object sender, MouseEventArgs e)
	{
		var position = GetPosition(PointerPosition(e, _platformView!));
		var current = TrackingPoint(e);
		foreach (var pointer in Recognizers<PointerGestureRecognizer>())
			pointer.SendPointerMoved(_view!, position);

#if !NET10_0
		foreach (var longPress in _longPresses.ToArray())
		{
			if (Distance(longPress.Start, current) <= longPress.Recognizer.AllowableMovement)
				continue;
			longPress.Timer.Stop();
			_longPresses.Remove(longPress);
		}
#endif

		if (_pressPoint is WpfPoint pressed && Distance(pressed, current) >= SystemParameters.MinimumHorizontalDragDistance)
			_pressTapEligible = false;

		if (_pressPoint is not WpfPoint start || _pressButton != ButtonsMask.Primary || ButtonState(e, ButtonsMask.Primary) != MouseButtonState.Pressed)
			return;

		var moved = Distance(start, current) >= SystemParameters.MinimumHorizontalDragDistance;
		if (!_isPanning && !moved)
			return;

		var totalX = current.X - start.X;
		var totalY = current.Y - start.Y;
		var pans = Recognizers<PanGestureRecognizer>().ToArray();
		if (pans.Length > 0 && !_isPanning)
		{
			// The innermost view with a pan recognizer owns the gesture, as on WinUI; ancestors see the
			// claimed move (or another element's capture) and do not start their own pan.
			if (IsClaimed(e) || (Mouse.Captured is { } captured && !ReferenceEquals(captured, _platformView)))
				return;
			if (!_platformView!.IsMouseCaptured && !_platformView.CaptureMouse())
				return;
			_isPanning = true;
			CancelLongPress();
			_panId = Interlocked.Increment(ref _nextPanId);
			foreach (var pan in pans)
				((IPanGestureController)pan).SendPanStarted(_view!, _panId);
		}
		if (_isPanning)
		{
			Claim(e);
			foreach (var pan in pans)
				((IPanGestureController)pan).SendPan(_view!, totalX, totalY, _panId);
		}

		// DragStarting is raised once per press, as on WinUI, even if a handler cancels it.
		if (!_dragStarted && !_dragAttempted && moved && !IsClaimed(e, allowSelf: true))
		{
			_dragAttempted = true;
			StartDrag(position, e);
		}
	}

	void OnMouseUp(object sender, MouseButtonEventArgs e)
	{
		var button = ToButtonsMask(e.ChangedButton);
		var position = GetPosition(PointerPosition(e, _platformView!));
		var current = TrackingPoint(e);
		foreach (var pointer in Recognizers<PointerGestureRecognizer>())
			if ((pointer.Buttons & button) == button)
				pointer.SendPointerReleased(_view!, position, button: button);

		if (_pressPoint is not WpfPoint start || button != _pressButton)
			return;

		var wasPanning = _isPanning;
		_isPanning = false;
		if (wasPanning)
			foreach (var pan in Recognizers<PanGestureRecognizer>())
				((IPanGestureController)pan).SendPanCompleted(_view!, _panId);

		var swiped = false;
		if (button == ButtonsMask.Primary)
		{
			var totalX = current.X - start.X;
			var totalY = current.Y - start.Y;
			foreach (var swipe in Recognizers<SwipeGestureRecognizer>())
			{
				var controller = (ISwipeGestureController)swipe;
				controller.SendSwipe(_view!, totalX, totalY);
				swiped |= controller.DetectSwipe(_view!, swipe.Direction);
			}
		}

		// A tap is a press and release without significant movement. WinUI routes a recognized tap
		// to the innermost view only. Its second click raises a double tap, which goes to the
		// double-tap recognizers when there are any and otherwise to the single-tap ones; a third
		// click starts over. Secondary-button taps are always single taps.
		var moved = Distance(start, current) >= SystemParameters.MinimumHorizontalDragDistance;
		var isTap = _pressTapEligible && !wasPanning && !_dragStarted && !_longPressCompleted && !swiped && !moved;
		if (isTap && !IsClaimed(e))
		{
			var taps = SelectTaps(button, _pressClickCount);
			foreach (var tap in taps)
				tap.SendTapped(_view!, position);
			if (taps.Length > 0)
				Claim(e);
		}

		ResetPress();
		_lastPressWasTap = isTap;
		if (isTap)
		{
			_lastTapTimestamp = _pressTimestamp;
			_lastTapPoint = start;
			_lastTapButton = button;
		}
	}

	bool IsDoubleClick(int timestamp, WpfPoint point)
	{
		var elapsed = unchecked(timestamp - _lastTapTimestamp);
		return elapsed >= 0 && elapsed <= NativeMethods.GetDoubleClickTime()
			&& Math.Abs(point.X - _lastTapPoint.X) <= NativeMethods.GetSystemMetrics(NativeMethods.SM_CXDOUBLECLK) / 2.0
			&& Math.Abs(point.Y - _lastTapPoint.Y) <= NativeMethods.GetSystemMetrics(NativeMethods.SM_CYDOUBLECLK) / 2.0;
	}

	static class NativeMethods
	{
		public const int SM_CXDOUBLECLK = 36;
		public const int SM_CYDOUBLECLK = 37;

		[System.Runtime.InteropServices.DllImport("user32.dll")]
		public static extern int GetDoubleClickTime();

		[System.Runtime.InteropServices.DllImport("user32.dll")]
		public static extern int GetSystemMetrics(int index);
	}

	TapGestureRecognizer[] SelectTaps(ButtonsMask button, int clickCount)
	{
		var all = Recognizers<TapGestureRecognizer>().Where(tap => (tap.Buttons & button) == button);
		if (button != ButtonsMask.Primary)
			return all.Where(static tap => tap.NumberOfTapsRequired == 1).ToArray();

		if (clickCount % 2 == 0)
		{
			var doubles = all.Where(static tap => tap.NumberOfTapsRequired == 2).ToArray();
			if (doubles.Length > 0)
				return doubles;
		}
		return all.Where(static tap => tap.NumberOfTapsRequired == 1).ToArray();
	}

	void ResetPress()
	{
		CancelLongPress();
		_pressPoint = null;
		_isPanning = false;
		_dragStarted = false;
		_dragAttempted = false;
		if (_platformView!.IsMouseCaptured)
			_platformView.ReleaseMouseCapture();
	}

	void OnLostMouseCapture(object sender, MouseEventArgs e)
	{
		// Capture taken by another element (or the drag-and-drop loop) ends the pan.
		if (!_isPanning)
			return;
		_isPanning = false;
		_pressTapEligible = false;
		// The press is over for gestures: a further move with the button still down must not start
		// a second pan.
		_pressPoint = null;
		_lastPressWasTap = false;
		foreach (var pan in Recognizers<PanGestureRecognizer>())
			((IPanGestureController)pan).SendPanCanceled(_view!, _panId);
	}

	static bool IsPressed(MouseEventArgs e, ButtonsMask button) =>
		ButtonState(e, button) == MouseButtonState.Pressed;

	// A bubbling mouse event is shared by the view and its ancestors; the first view that recognizes
	// a pan or tap claims the event so ancestors do not recognize the same gesture again. Claims are
	// keyed by the event args, so nested input (for example during a modal drag loop) cannot
	// overwrite an outer claim, and nothing is retained once the event is gone.
	static readonly System.Runtime.CompilerServices.ConditionalWeakTable<RoutedEventArgs, WeakReference<FrameworkElement>> _claims = new();

	void Claim(RoutedEventArgs e)
	{
		if (!_claims.TryGetValue(e, out _))
			_claims.Add(e, new WeakReference<FrameworkElement>(_platformView!));
	}

	bool IsClaimed(RoutedEventArgs e, bool allowSelf = false) =>
		_claims.TryGetValue(e, out var owner) &&
		!(allowSelf && owner.TryGetTarget(out var element) && ReferenceEquals(element, _platformView));

	void OnMouseEnter(object sender, MouseEventArgs e)
	{
		var position = GetPosition(e.GetPosition(_platformView));
		foreach (var pointer in Recognizers<PointerGestureRecognizer>())
			pointer.SendPointerEntered(_view!, position);
	}

	void OnMouseLeave(object sender, MouseEventArgs e)
	{
		var position = GetPosition(e.GetPosition(_platformView));
		foreach (var pointer in Recognizers<PointerGestureRecognizer>())
			pointer.SendPointerExited(_view!, position);
		CancelLongPress();

		// While a pan holds mouse capture the pointer may leave the view; the pan keeps tracking
		// and completes on release, as it does on WinUI.
		if (_platformView!.IsMouseCaptured)
			return;

		if (_isPanning)
			foreach (var pan in Recognizers<PanGestureRecognizer>())
				((IPanGestureController)pan).SendPanCanceled(_view!, _panId);
		_isPanning = false;
		_pressPoint = null;
	}
	void OnMouseWheel(object sender, MouseWheelEventArgs e)
	{
		if ((CurrentModifiers() & ModifierKeys.Control) == 0)
			return;

		var position = GetPosition(e.GetPosition(_platformView));
		var pinches = Recognizers<PinchGestureRecognizer>().ToArray();
		if (pinches.Length == 0)
			return;
		foreach (var pinch in pinches)
		{
			var controller = (IPinchGestureController)pinch;
			controller.SendPinchStarted(_view!, position(null) ?? MauiPoint.Zero);
			controller.SendPinch(_view!, e.Delta > 0 ? 1.1 : 0.9, position(null) ?? MauiPoint.Zero);
			controller.SendPinchEnded(_view!);
		}
		e.Handled = true;
	}

	void StartDrag(Func<IElement?, MauiPoint?> position, RoutedEventArgs e)
	{
		var drag = Recognizers<DragGestureRecognizer>().FirstOrDefault(static recognizer => recognizer.CanDrag);
		if (drag == null)
			return;

		var args = drag.SendDragStarting(_view!, position);
#pragma warning disable CS0618
		if (args.Cancel || args.Handled)
			return;
#pragma warning restore CS0618
		_dragStarted = true;
		Claim(e);
		_dragData = args.Data;
		// Releasing capture cancels a pan running on this view (OnLostMouseCapture).
		if (_platformView!.IsMouseCaptured)
			_platformView.ReleaseMouseCapture();
		var dataObject = new DataObject(typeof(DataPackage), _dragData);
		if (!string.IsNullOrEmpty(_dragData.Text))
			dataObject.SetText(_dragData.Text);
		try
		{
			DragDrop.DoDragDrop(_platformView, dataObject, DragDropEffects.Copy | DragDropEffects.Move);
		}
		finally
		{
			// DoDragDrop is modal and consumes the button release that ends the drag, so OnMouseUp
			// never runs for this press; any drop on this view has already been delivered.
			_dragData = null;
			ResetPress();
		}
		drag.SendDropCompleted(new DropCompletedEventArgs());
	}

	bool HasDropRecognizer() => Recognizers<DropGestureRecognizer>().Any();

	void OnDragOver(object sender, System.Windows.DragEventArgs e)
	{
		if (!Recognizers<DropGestureRecognizer>().Any(static recognizer => recognizer.AllowDrop))
			return;
		var package = GetDragData(e);
		var args = new Microsoft.Maui.Controls.DragEventArgs(package);
		foreach (var drop in Recognizers<DropGestureRecognizer>().Where(static recognizer => recognizer.AllowDrop))
			drop.SendDragOver(args);
		e.Effects = ToWpfEffect(args.AcceptedOperation);
		e.Handled = true;
	}

	// WPF raises DragLeave on the element the drag moves off, and it bubbles, so moving between two parts of
	// this view arrives here although the drag is still over it; WinUI raises DragLeave only when the drag
	// leaves the view. WPF's drop target handles one pointer move by routing DragLeave to the old element
	// and then, straight after in the same call and at the same drop point, DragEnter to the new one (or
	// nothing, if no element under the pointer accepts drops). So the leave is held and resolved by what
	// follows: dropped if it is that DragEnter and it is for a part of this view, and otherwise sent before
	// the next drag event, or once the dispatcher is idle if there is none.
	sealed class PendingDragLeave(Microsoft.Maui.Controls.DragEventArgs args, object source, System.Windows.Point dropPoint)
	{
		public Microsoft.Maui.Controls.DragEventArgs Args { get; } = args;
		public object Source { get; } = source;
		public System.Windows.Point DropPoint { get; } = dropPoint;
		public bool InRoute { get; set; } = true;
	}

	void OnPreviewDragEnter(object sender, System.Windows.DragEventArgs e)
	{
		// The root is the only element every drag event in the window passes through, before and after its
		// target, so it is where the end of a leave and what follows it can be observed. It is only needed
		// while this view raises DragLeave, and is released when the view leaves the tree.
		_pendingDragLeave = null;
		var root = Recognizers<DropGestureRecognizer>().Any(static recognizer => recognizer.AllowDrop)
			? PresentationSource.FromVisual(_platformView!)?.RootVisual as UIElement
			: null;
		SetDragRoot(root);
	}

	void OnDragTargetUnloaded(object sender, RoutedEventArgs e)
	{
		// A drag cannot still be over a view that left the tree.
		FlushDragLeave();
		SetDragRoot(null);
	}

	void SetDragRoot(UIElement? root)
	{
		if (ReferenceEquals(root, _dragRoot))
			return;
		if (_dragRoot is { } previous)
		{
			previous.RemoveHandler(UIElement.DragLeaveEvent, (DragEventHandler)OnRootDragLeave);
			previous.RemoveHandler(UIElement.PreviewDragEnterEvent, (DragEventHandler)OnRootPreviewDragEnter);
			previous.RemoveHandler(UIElement.PreviewDragOverEvent, (DragEventHandler)OnRootPreviewDragEvent);
			previous.RemoveHandler(UIElement.PreviewDragLeaveEvent, (DragEventHandler)OnRootPreviewDragEvent);
			previous.RemoveHandler(UIElement.PreviewDropEvent, (DragEventHandler)OnRootPreviewDragEvent);
		}
		_dragRoot = root;
		if (root is null)
			return;
		root.AddHandler(UIElement.DragLeaveEvent, (DragEventHandler)OnRootDragLeave, handledEventsToo: true);
		root.AddHandler(UIElement.PreviewDragEnterEvent, (DragEventHandler)OnRootPreviewDragEnter, handledEventsToo: true);
		root.AddHandler(UIElement.PreviewDragOverEvent, (DragEventHandler)OnRootPreviewDragEvent, handledEventsToo: true);
		root.AddHandler(UIElement.PreviewDragLeaveEvent, (DragEventHandler)OnRootPreviewDragEvent, handledEventsToo: true);
		root.AddHandler(UIElement.PreviewDropEvent, (DragEventHandler)OnRootPreviewDragEvent, handledEventsToo: true);
	}

	void OnDragLeave(object sender, System.Windows.DragEventArgs e)
	{
		if (!Recognizers<DropGestureRecognizer>().Any(static recognizer => recognizer.AllowDrop))
			return;
		var args = new Microsoft.Maui.Controls.DragEventArgs(GetDragData(e));
		// A drag that leaves the window or is cancelled reports no buttons and is never followed by a DragEnter.
		const DragDropKeyStates buttons = DragDropKeyStates.LeftMouseButton | DragDropKeyStates.RightMouseButton | DragDropKeyStates.MiddleMouseButton;
		if ((e.KeyStates & buttons) == 0 || _dragRoot is null)
		{
			_pendingDragLeave = null;
			SendDragLeave(args);
			return;
		}
		_pendingDragLeave ??= new PendingDragLeave(args, e.OriginalSource, DropPoint(e));
	}

	// The point WPF's drop target stored for the call that raised the event: relative to the element under
	// the pointer, or in client pixels when there is none. Every event of one call carries the same value.
	static System.Windows.Point DropPoint(System.Windows.DragEventArgs e) =>
		e.OriginalSource is IInputElement source ? e.GetPosition(source) : default;

	void OnRootDragLeave(object sender, System.Windows.DragEventArgs e)
	{
		if (_pendingDragLeave is not { InRoute: true } pending)
			return;
		pending.InRoute = false;
		// Idle priority keeps a handler that pumps the dispatcher later in this route (as Dispatcher.Invoke at
		// a busier priority does) from sending the leave before the DragEnter that follows it; one that waits
		// for the dispatcher to go idle there, or shows a modal window, still can.
		_platformView!.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () =>
		{
			if (ReferenceEquals(_pendingDragLeave, pending))
				FlushDragLeave();
		});
	}

	void OnRootPreviewDragEnter(object sender, System.Windows.DragEventArgs e)
	{
		if (_pendingDragLeave is not { InRoute: false } pending)
			return;
		var point = DropPoint(e);
		// One call moves the drag between two different elements, at one drop point. A later call that
		// re-enters can only collide with that when it enters a different element at a point local to it
		// that equals, to a hundredth, the client pixels where the drag left; the leave is then lost while
		// the drag is back over this view.
		var sameMove = !ReferenceEquals(e.OriginalSource, pending.Source) &&
			Math.Abs(point.X - pending.DropPoint.X) < 0.01 && Math.Abs(point.Y - pending.DropPoint.Y) < 0.01;
		if (sameMove && IsPartOfThisView(e.OriginalSource))
			_pendingDragLeave = null;
		else
			FlushDragLeave();
	}

	void OnRootPreviewDragEvent(object sender, System.Windows.DragEventArgs e)
	{
		if (_pendingDragLeave is { InRoute: false })
			FlushDragLeave();
	}

	void FlushDragLeave()
	{
		var pending = _pendingDragLeave;
		_pendingDragLeave = null;
		if (pending is not null)
			SendDragLeave(pending.Args);
	}

	void SendDragLeave(Microsoft.Maui.Controls.DragEventArgs args)
	{
		foreach (var drop in Recognizers<DropGestureRecognizer>().Where(static recognizer => recognizer.AllowDrop).ToArray())
			drop.SendDragLeave(args);
	}

	bool IsPartOfThisView(object source)
	{
		var element = source as DependencyObject;
		while (element is ContentElement content)
			element = ContentOperations.GetParent(content) ?? LogicalTreeHelper.GetParent(content);
		return ReferenceEquals(element, _platformView) ||
			(element is Visual or System.Windows.Media.Media3D.Visual3D && _platformView!.IsAncestorOf(element));
	}

	async void OnDrop(object sender, System.Windows.DragEventArgs e)
	{
		var drops = Recognizers<DropGestureRecognizer>().Where(static recognizer => recognizer.AllowDrop).ToArray();
		if (drops.Length == 0)
			return;
		// Mark handled before awaiting: the routed event continues to ancestors at the first await.
		e.Handled = true;
		var args = new DropEventArgs(GetDragData(e).View);
		foreach (var drop in drops)
			await drop.SendDrop(args);
	}

	DataPackage GetDragData(System.Windows.DragEventArgs e) =>
		e.Data.GetData(typeof(DataPackage)) as DataPackage ?? _dragData ?? FromExternalData(e.Data);

	static readonly string[] ImageExtensions = [".png", ".jpg", ".jpeg", ".gif", ".bmp", ".tif", ".tiff", ".ico", ".webp"];

	// Data dragged in from another application carries no MAUI DataPackage; map the common formats so
	// drop targets can read them as they do on WinUI.
	internal static DataPackage FromExternalData(IDataObject data)
	{
		var package = new DataPackage();
		var text = TryGet<string>(data, DataFormats.UnicodeText) ?? TryGet<string>(data, DataFormats.Text);
		if (text is not null)
			package.Text = text;

		if (TryGet<string[]>(data, DataFormats.FileDrop) is { Length: > 0 } files)
		{
			package.Properties["FileDrop"] = files;
			var image = files.FirstOrDefault(static file => ImageExtensions.Contains(System.IO.Path.GetExtension(file), StringComparer.OrdinalIgnoreCase));
			if (image is not null)
				package.Image = Microsoft.Maui.Controls.ImageSource.FromFile(image);
		}

		return package;
	}

	static T? TryGet<T>(IDataObject data, string format) where T : class
	{
		try
		{
			return data.GetDataPresent(format) ? data.GetData(format) as T : null;
		}
		catch (System.Runtime.InteropServices.COMException)
		{
			return null;
		}
	}

	IEnumerable<T> Recognizers<T>() where T : IGestureRecognizer =>
		_view!.GestureRecognizers.OfType<T>();

	Func<IElement?, MauiPoint?> GetPosition(WpfPoint point)
	{
		// Mouse-leave and similar events can arrive after navigation has removed the view from its
		// window; screen conversion then throws, so report an unknown relative position instead.
		WpfPoint? screen = IsConnected(_platformView!) ? _platformView!.PointToScreen(point) : null;
		return relativeTo =>
		{
			if (relativeTo?.Handler?.PlatformView is FrameworkElement relativePlatformView)
			{
				if (screen is null || !IsConnected(relativePlatformView))
					return null;

				var translated = relativePlatformView.PointFromScreen(screen.Value);
				return new MauiPoint(translated.X, translated.Y);
			}
			return new MauiPoint(point.X, point.Y);
		};
	}

	static bool IsConnected(Visual visual) => PresentationSource.FromVisual(visual) is not null;

	void CancelLongPress()
	{
#if !NET10_0
		foreach (var longPress in _longPresses)
			longPress.Timer.Stop();
		_longPresses.Clear();
#endif
	}

	static double Distance(WpfPoint first, WpfPoint second) =>
		Math.Sqrt(Math.Pow(second.X - first.X, 2) + Math.Pow(second.Y - first.Y, 2));

	static DragDropEffects ToWpfEffect(DataPackageOperation operation) =>
		operation == DataPackageOperation.None ? DragDropEffects.None : DragDropEffects.Copy;

	static void EnsureHitTestable(FrameworkElement view)
	{
		if (view is System.Windows.Controls.Control control && control.Background == null)
			control.Background = System.Windows.Media.Brushes.Transparent;
		else if (view is System.Windows.Controls.Panel panel && panel.Background == null)
			panel.Background = System.Windows.Media.Brushes.Transparent;
	}

	static int _nextPanId;

	public void Dispose()
	{
		CancelLongPress();
		foreach (var detach in _detach)
			detach();
		_detach.Clear();
		_platformView?.ReleaseMouseCapture();
	}
}
