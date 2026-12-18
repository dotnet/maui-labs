using System.Collections;
using System.Collections.Specialized;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Handlers;
using Microsoft.Maui.Platform;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

/// <summary>
/// CarouselView handler using Gtk.Stack for one-item-at-a-time display
/// with animated slide transitions. Navigation via swipe gesture,
/// programmatic Position/CurrentItem changes, or IndicatorView.
/// </summary>
public class CarouselViewHandler : GtkViewHandler<IView, Gtk.Box>
{
	const double MinimumSwipeVelocity = 50;

	Gtk.Stack? _stack;
	Gtk.GestureSwipe? _swipeGesture;
	readonly List<RealizedPage> _pages = new();
	readonly Dictionary<Gtk.Widget, Platform.GtkAllocationObserver> _itemAllocations = new();
	INotifyCollectionChanged? _observedCollection;
	object? _populatedItemsSource;
	DataTemplate? _populatedItemTemplate;
	bool _isPopulated;
	int _currentPosition;
	bool _isVertical;
	bool _updatingPosition;
	bool _updatingCurrentItem;
	int _nextPageId;
	readonly Platform.GtkUiThread _uiThread = new();
	readonly object _pendingLock = new();
	readonly List<PendingChange> _pendingChanges = new();
	NotifyCollectionChangedEventHandler? _collectionChangedHandler;
	int _subscriptionGeneration;
	bool _drainScheduled;
	bool _draining;
	bool _suppressSelectionWrites;
	int _rebuildRetries;

	readonly record struct PendingChange(int Generation, NotifyCollectionChangedEventArgs Args);

	sealed class RealizedPage(CarouselView owner, string name, object? item, View? view, Gtk.Widget widget)
	{
		public CarouselView Owner { get; } = owner;
		public string Name { get; } = name;
		public object? Item { get; } = item;
		public View? View { get; } = view;
		public Gtk.Widget Widget { get; } = widget;
	}

	public static IPropertyMapper<IView, CarouselViewHandler> Mapper =
		new PropertyMapper<IView, CarouselViewHandler>(ViewMapper)
		{
			["ItemsSource"] = MapItemsSource,
			["Position"] = MapPosition,
			["CurrentItem"] = MapCurrentItem,
			["Loop"] = MapLoop,
			["IsBounceEnabled"] = MapIsBounceEnabled,
			["IsSwipeEnabled"] = MapIsSwipeEnabled,
			["PeekAreaInsets"] = MapPeekAreaInsets,
			["ItemTemplate"] = MapItemsSource,
			["ItemsLayout"] = MapItemsLayout,
		};

	public CarouselViewHandler() : base(Mapper) { }

	protected override Gtk.Box CreatePlatformView()
	{
		var outer = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
		outer.SetVexpand(true);
		outer.SetHexpand(true);
		outer.SetOverflow(Gtk.Overflow.Hidden);

		_stack = Gtk.Stack.New();
		_stack.SetTransitionType(Gtk.StackTransitionType.SlideLeft);
		_stack.SetTransitionDuration(250);
		_stack.SetVexpand(true);
		_stack.SetHexpand(true);
		_stack.SetOverflow(Gtk.Overflow.Hidden);

		outer.Append(_stack);
		return outer;
	}

	protected override void ConnectHandler(Gtk.Box platformView)
	{
		base.ConnectHandler(platformView);

		_swipeGesture = Gtk.GestureSwipe.New();
		_swipeGesture.OnSwipe += OnSwipe;
		platformView.AddController(_swipeGesture);
	}

	protected override void DisconnectHandler(Gtk.Box platformView)
	{
		UnhookCollectionChanged();
		if (_swipeGesture != null)
		{
			_swipeGesture.OnSwipe -= OnSwipe;
			platformView.RemoveController(_swipeGesture);
			_swipeGesture = null;
		}
		ClearRealizedItems();
		_populatedItemsSource = null;
		_populatedItemTemplate = null;
		_isPopulated = false;
		base.DisconnectHandler(platformView);
	}

	void OnSwipe(Gtk.GestureSwipe sender, Gtk.GestureSwipe.SwipeSignalArgs args)
	{
		DrainPendingChanges();
		if (_pages.Count == 0 || VirtualView is not CarouselView cv || !cv.IsSwipeEnabled)
			return;

		double velocity = _isVertical ? args.VelocityY : args.VelocityX;
		double crossAxisVelocity = _isVertical ? args.VelocityX : args.VelocityY;
		double speed = Math.Abs(velocity);
		if (speed <= MinimumSwipeVelocity || speed <= Math.Abs(crossAxisVelocity))
			return;

		bool forward = velocity < 0;
		int newPos = forward ? _currentPosition + 1 : _currentPosition - 1;

		if (cv.Loop)
			newPos = ((newPos % _pages.Count) + _pages.Count) % _pages.Count;
		else
			newPos = Math.Clamp(newPos, 0, _pages.Count - 1);

		if (newPos != _currentPosition)
		{
			if (_stack != null)
			{
				_stack.SetTransitionType(_isVertical
					? (forward ? Gtk.StackTransitionType.SlideUp : Gtk.StackTransitionType.SlideDown)
					: (forward ? Gtk.StackTransitionType.SlideLeft : Gtk.StackTransitionType.SlideRight));
			}
			_currentPosition = newPos;
			_updatingPosition = true;
			try
			{
				((IElementController)cv).SetValueFromRenderer(CarouselView.PositionProperty, newPos);
			}
			finally
			{
				_updatingPosition = false;
			}
			SyncCurrentItem(cv, newPos);
			ShowCurrentPage();
		}
	}

	public static void MapItemsSource(CarouselViewHandler handler, IView view)
	{
		if (view is not CarouselView cv) return;

		var collection = cv.ItemsSource as INotifyCollectionChanged;
		if (!ReferenceEquals(collection, handler._observedCollection))
		{
			handler.UnhookCollectionChanged();
			if (collection != null)
			{
				handler._observedCollection = collection;
				// Tag notifications with the subscription they came from; unhooking or swapping the source
				// invalidates the generation, so a late notification from an old subscription is dropped.
				int generation = handler._subscriptionGeneration;
				handler._collectionChangedHandler = (_, e) => handler.EnqueueCollectionChange(generation, e);
				collection.CollectionChanged += handler._collectionChangedHandler;
			}
		}

		if (!handler._isPopulated
			|| !ReferenceEquals(cv.ItemsSource, handler._populatedItemsSource)
			|| !ReferenceEquals(cv.ItemTemplate, handler._populatedItemTemplate))
		{
			handler.PopulateItems(cv);
		}
	}

	/// <summary>
	/// Every notification goes through one ordered queue, whichever thread raised it, so it can never
	/// be applied ahead of an earlier one or twice.
	/// </summary>
	void EnqueueCollectionChange(int generation, NotifyCollectionChangedEventArgs e)
	{
		bool schedule = false;
		lock (_pendingLock)
		{
			if (generation != _subscriptionGeneration)
				return;
			_pendingChanges.Add(new PendingChange(generation, e));
			if (!_uiThread.IsCurrent && !_drainScheduled)
				schedule = _drainScheduled = true;
		}

		if (_uiThread.IsCurrent)
			DrainPendingChanges();
		else if (schedule)
			_uiThread.Post(() =>
			{
				lock (_pendingLock)
					_drainScheduled = false;
				DrainPendingChanges();
			});
	}

	bool HasPendingChanges
	{
		get
		{
			lock (_pendingLock)
				return _pendingChanges.Count > 0;
		}
	}

	/// <summary>
	/// Applies queued changes in order on the GTK thread. Not reentrant: a change raised while draining
	/// (for example by a PositionChanged listener) is appended behind the remaining ones.
	/// </summary>
	void DrainPendingChanges()
	{
		if (_draining || !_uiThread.IsCurrent)
			return;

		_draining = true;
		bool retryLater = false;
		try
		{
			while (true)
			{
				NotifyCollectionChangedEventArgs args;
				bool last;
				lock (_pendingLock)
				{
					_pendingChanges.RemoveAll(change => change.Generation != _subscriptionGeneration);
					if (_pendingChanges.Count == 0)
						break;
					args = _pendingChanges[0].Args;
					_pendingChanges.RemoveAt(0);
					last = _pendingChanges.Count == 0;
				}

				if (VirtualView is not CarouselView cv)
					continue;

				// The source may already be ahead of an earlier queued change, so only the last one
				// can be checked against the source's current count.
				if (!ApplyCollectionChange(cv, args, validateCount: last, out retryLater))
				{
					// A rebuild reads the current source, which covers everything still queued.
					if (retryLater)
						break;
				}
			}
		}
		finally
		{
			_draining = false;
		}

		if (retryLater)
			_uiThread.Post(DrainPendingChanges);
	}

	/// <summary>
	/// Drains before a selection mapping resolves against the pages. The caller's requested Position or
	/// CurrentItem is left untouched: the drain doesn't write the selection back, the mapping does.
	/// </summary>
	void DrainPendingChangesForMapping()
	{
		if (_draining || !_uiThread.IsCurrent || !HasPendingChanges)
			return;

		_suppressSelectionWrites = true;
		try
		{
			DrainPendingChanges();
		}
		finally
		{
			_suppressSelectionWrites = false;
		}
	}

	/// <returns>False when the carousel was rebuilt from the current source.</returns>
	bool ApplyCollectionChange(CarouselView cv, NotifyCollectionChangedEventArgs e, bool validateCount, out bool retryLater)
	{
		retryLater = false;
		if (e.Action != NotifyCollectionChangedAction.Reset && TryApplyCollectionChange(cv, e, validateCount))
			return true;

		try
		{
			PopulateItems(cv);
			_rebuildRetries = 0;
		}
		catch (InvalidOperationException ex)
		{
			// The source changed from another thread while it was enumerated. Rebuild again shortly,
			// but not forever.
			if (++_rebuildRetries <= 3)
			{
				retryLater = true;
				lock (_pendingLock)
					_pendingChanges.Add(new PendingChange(_subscriptionGeneration, new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset)));
			}
			else
			{
				_rebuildRetries = 0;
				Console.WriteLine($"[CarouselView] Could not enumerate ItemsSource: {ex.Message}");
			}
		}
		return false;
	}

	void UnhookCollectionChanged()
	{
		if (_observedCollection != null && _collectionChangedHandler != null)
			_observedCollection.CollectionChanged -= _collectionChangedHandler;
		_observedCollection = null;
		_collectionChangedHandler = null;
		lock (_pendingLock)
		{
			_subscriptionGeneration++;
			_pendingChanges.Clear();
		}
	}

	public static void MapPosition(CarouselViewHandler handler, IView view)
	{
		if (handler._updatingPosition || view is not CarouselView cv) return;
		handler.DrainPendingChangesForMapping();
		if (handler._pages.Count == 0)
		{
			handler._currentPosition = cv.Position;
			return;
		}

		int newPos = Math.Clamp(cv.Position, 0, handler._pages.Count - 1);
		if (newPos != handler._currentPosition && handler._stack != null)
		{
			bool forward = newPos > handler._currentPosition;
			handler._stack.SetTransitionType(handler._isVertical
				? (forward ? Gtk.StackTransitionType.SlideUp : Gtk.StackTransitionType.SlideDown)
				: (forward ? Gtk.StackTransitionType.SlideLeft : Gtk.StackTransitionType.SlideRight));
		}
		handler._currentPosition = newPos;
		handler.ShowCurrentPage();
		handler.SyncCurrentItem(cv, newPos);
	}

	public static void MapCurrentItem(CarouselViewHandler handler, IView view)
	{
		if (handler._updatingCurrentItem || view is not CarouselView cv) return;
		handler.DrainPendingChangesForMapping();
		if (cv.CurrentItem == null || handler._pages.Count == 0) return;

		int idx = handler.FindNearestItemIndex(cv.CurrentItem, cv.Position);
		if (idx < 0)
			return;
		if (idx == handler._currentPosition)
		{
			handler.UpdatePositionFromHandler(cv, idx);
			return;
		}

		if (handler._stack != null)
		{
			bool forward = idx > handler._currentPosition;
			handler._stack.SetTransitionType(handler._isVertical
				? (forward ? Gtk.StackTransitionType.SlideUp : Gtk.StackTransitionType.SlideDown)
				: (forward ? Gtk.StackTransitionType.SlideLeft : Gtk.StackTransitionType.SlideRight));
		}

		handler._currentPosition = idx;
		handler.UpdatePositionFromHandler(cv, idx);
		handler.ShowCurrentPage();
	}

	public static void MapItemsLayout(CarouselViewHandler handler, IView view)
	{
		if (view is not CarouselView cv) return;
		handler._isVertical = cv.ItemsLayout is LinearItemsLayout l && l.Orientation == ItemsLayoutOrientation.Vertical;
	}

	public static void MapPeekAreaInsets(CarouselViewHandler handler, IView view)
	{
		if (view is not CarouselView cv || handler._stack == null) return;
		var insets = cv.PeekAreaInsets;
		handler._stack.SetMarginStart((int)insets.Left);
		handler._stack.SetMarginEnd((int)insets.Right);
		handler._stack.SetMarginTop((int)insets.Top);
		handler._stack.SetMarginBottom((int)insets.Bottom);
		handler.PlatformView?.QueueResize();
	}

	public static void MapLoop(CarouselViewHandler handler, IView view) { }
	public static void MapIsBounceEnabled(CarouselViewHandler handler, IView view) { }
	public static void MapIsSwipeEnabled(CarouselViewHandler handler, IView view) { }

	public override Size GetDesiredSize(double widthConstraint, double heightConstraint)
	{
		if (VirtualView is not CarouselView cv)
			return base.GetDesiredSize(widthConstraint, heightConstraint);

		IView iview = cv;
		var insets = cv.PeekAreaInsets;
		double width = !double.IsNaN(iview.Width) ? iview.Width
			: !double.IsInfinity(widthConstraint) ? widthConstraint
			: 0;
		double height = !double.IsNaN(iview.Height) ? iview.Height : 0;

		if ((double.IsNaN(iview.Width) && double.IsInfinity(widthConstraint)) || double.IsNaN(iview.Height))
		{
			var activeView = GetCurrentPageView() ?? _pages.Select(p => p.View).FirstOrDefault(v => v != null);
			if (activeView != null)
			{
				var availW = width > 0 ? Math.Max(0, width - insets.HorizontalThickness) : double.PositiveInfinity;
				var availH = height > 0
					? Math.Max(0, height - insets.VerticalThickness)
					: (double.IsInfinity(heightConstraint) ? double.PositiveInfinity : Math.Max(0, heightConstraint - insets.VerticalThickness));
				var measured = ((IView)activeView).Measure(availW, availH);
				if (double.IsNaN(iview.Width) && double.IsInfinity(widthConstraint))
					width = measured.Width + insets.HorizontalThickness;
				if (double.IsNaN(iview.Height))
					height = measured.Height + insets.VerticalThickness;
			}
			else
			{
				var fallback = base.GetDesiredSize(widthConstraint, heightConstraint);
				if (double.IsNaN(iview.Width) && double.IsInfinity(widthConstraint))
					width = fallback.Width;
				if (double.IsNaN(iview.Height))
					height = fallback.Height;
			}
		}

		return new Size(
			Microsoft.Maui.Layouts.LayoutManager.ResolveConstraints(
				widthConstraint, iview.Width, Math.Max(1, width), iview.MinimumWidth, iview.MaximumWidth),
			Microsoft.Maui.Layouts.LayoutManager.ResolveConstraints(
				heightConstraint, iview.Height, Math.Max(1, height), iview.MinimumHeight, iview.MaximumHeight));
	}

	public override void PlatformArrange(Rect rect)
	{
		base.PlatformArrange(rect);
		ArrangeCurrentPageIfReady(rect.Size);
	}

	void PopulateItems(CarouselView cv)
	{
		if (_stack == null) return;

		// This reads the source as it is now, so earlier queued changes are already included.
		lock (_pendingLock)
			_pendingChanges.Clear();
		ClearRealizedItems();
		_populatedItemsSource = cv.ItemsSource;
		_populatedItemTemplate = cv.ItemTemplate;
		_isPopulated = true;

		if (cv.ItemsSource is not IEnumerable items)
		{
			SyncCurrentItem(cv, -1);
			return;
		}

		foreach (var item in items)
		{
			var page = CreatePage(cv, item);
			_pages.Add(page);
			_stack.AddNamed(page.Widget, page.Name);
		}

		SelectInitialPage(cv);
	}

	void SelectInitialPage(CarouselView cv)
	{
		if (_pages.Count == 0)
		{
			SyncCurrentItem(cv, -1);
			return;
		}

		var selectedIndex = cv.CurrentItem == null ? -1 : FindNearestItemIndex(cv.CurrentItem, cv.Position);
		_currentPosition = selectedIndex >= 0 ? selectedIndex : Math.Clamp(cv.Position, 0, _pages.Count - 1);
		UpdatePositionFromHandler(cv, _currentPosition);
		// The stack shows its first child on its own; jump to the selection instead of sliding there.
		ShowCurrentPage(animate: false);
		SyncCurrentItem(cv, _currentPosition);
	}

	RealizedPage CreatePage(CarouselView cv, object? item)
	{
		var name = $"page_{_nextPageId++}";
		Gtk.Widget? pageWidget = null;
		View? realizedView = null;

		if (cv.ItemTemplate != null && MauiContext != null)
		{
			try
			{
				var template = cv.ItemTemplate;
				var selected = template is DataTemplateSelector selector
					? selector.SelectTemplate(item, cv)
					: template;
				if (selected?.CreateContent() is View mauiView)
				{
					mauiView.BindingContext = item;
					cv.AddLogicalChild(mauiView);
					realizedView = mauiView;
					pageWidget = CreateRealizedPageWidget(mauiView);
				}
			}
			catch (Exception ex)
			{
				Console.WriteLine($"[CarouselView] ItemTemplate error: {ex.Message}");
			}
		}

		return new RealizedPage(cv, name, item, realizedView, pageWidget ?? CreateFallbackPage(item));
	}

	void UpdatePositionFromHandler(CarouselView cv, int position)
	{
		if (_suppressSelectionWrites || cv.Position == position)
			return;

		_updatingPosition = true;
		try
		{
			((IElementController)cv).SetValueFromRenderer(CarouselView.PositionProperty, position);
		}
		finally
		{
			_updatingPosition = false;
		}
	}

	/// <summary>
	/// Applies a collection change to the realized pages in place so existing item views keep their
	/// handlers and state. Returns false when the change can't be mapped and a rebuild is needed.
	/// </summary>
	bool TryApplyCollectionChange(CarouselView cv, NotifyCollectionChangedEventArgs e, bool validateCount)
	{
		if (_stack == null || !_isPopulated || !ReferenceEquals(cv.ItemsSource, _populatedItemsSource))
			return false;

		int oldCount = _pages.Count;
		int pageCount(NotifyCollectionChangedEventArgs a) => a.Action switch
		{
			NotifyCollectionChangedAction.Add => oldCount + (a.NewItems?.Count ?? 0),
			NotifyCollectionChangedAction.Remove => oldCount - (a.OldItems?.Count ?? 0),
			NotifyCollectionChangedAction.Replace => oldCount - (a.OldItems?.Count ?? 0) + (a.NewItems?.Count ?? 0),
			_ => oldCount,
		};
		if (validateCount && cv.ItemsSource is ICollection source && source.Count != pageCount(e))
			return false;

		var previous = oldCount == 0 ? null : _pages[Math.Clamp(_currentPosition, 0, oldCount - 1)];
		var removed = new List<RealizedPage>();
		int start;
		int replacementStart = 0, replacementCount = 0;

		switch (e.Action)
		{
			case NotifyCollectionChangedAction.Add:
				start = e.NewStartingIndex;
				if (e.NewItems is not { Count: > 0 } added || start < 0 || start > oldCount)
					return false;
				foreach (var item in added)
				{
					var page = CreatePage(cv, item);
					_pages.Insert(start++, page);
					_stack.AddNamed(page.Widget, page.Name);
				}
				break;

			case NotifyCollectionChangedAction.Remove:
				start = e.OldStartingIndex;
				if (e.OldItems is not { Count: > 0 } gone || start < 0 || start + gone.Count > oldCount)
					return false;
				removed.AddRange(_pages.GetRange(start, gone.Count));
				_pages.RemoveRange(start, gone.Count);
				break;

			case NotifyCollectionChangedAction.Replace:
				start = e.OldStartingIndex;
				if (e.OldItems is not { Count: > 0 } old || e.NewItems is not { Count: > 0 } replacements
					|| start < 0 || (e.NewStartingIndex != -1 && e.NewStartingIndex != start) || start + old.Count > oldCount)
					return false;
				// The old and new ranges may differ in length: swap just the affected range.
				removed.AddRange(_pages.GetRange(start, old.Count));
				_pages.RemoveRange(start, old.Count);
				replacementStart = start;
				replacementCount = replacements.Count;
				foreach (var item in replacements)
				{
					var page = CreatePage(cv, item);
					_pages.Insert(start++, page);
					_stack.AddNamed(page.Widget, page.Name);
				}
				break;

			case NotifyCollectionChangedAction.Move:
				start = e.OldStartingIndex;
				if (e.OldItems is not { Count: > 0 } moved || start < 0 || start + moved.Count > oldCount
					|| e.NewStartingIndex < 0 || e.NewStartingIndex + moved.Count > oldCount)
					return false;
				var range = _pages.GetRange(start, moved.Count);
				_pages.RemoveRange(start, moved.Count);
				_pages.InsertRange(e.NewStartingIndex, range);
				break;

			default:
				return false;
		}

		if (previous == null)
		{
			SelectInitialPage(cv);
			return true;
		}

		RealizedPage? current = previous;
		if (removed.Contains(previous))
		{
			// The selection went away: the item now at its index (or the last one) takes over.
			int fallback = e.Action == NotifyCollectionChangedAction.Replace
				? Math.Clamp(_currentPosition, replacementStart, replacementStart + replacementCount - 1)
				: Math.Min(e.OldStartingIndex, _pages.Count - 1);
			current = _pages.Count == 0 ? null : _pages[Math.Clamp(fallback, 0, _pages.Count - 1)];
		}

		if (current != null && !ReferenceEquals(current, previous))
		{
			_stack.SetVisibleChildFull(current.Name, Gtk.StackTransitionType.None);
		}

		foreach (var page in removed)
			DisposePage(page);

		if (current == null)
		{
			SyncCurrentItem(cv, -1);
			return true;
		}

		_currentPosition = _pages.IndexOf(current);
		UpdatePositionFromHandler(cv, _currentPosition);
		SyncCurrentItem(cv, _currentPosition);
		if (!ReferenceEquals(current, previous))
			ArrangeCurrentPageIfReady();
		return true;
	}

	int FindNearestItemIndex(object item, int position)
	{
		position = Math.Clamp(position, 0, _pages.Count - 1);

		// Prefer the exact instance so distinct but value-equal items keep their identity.
		int nearest = FindNearestIndex(position, page => ReferenceEquals(page.Item, item));
		return nearest >= 0 ? nearest : FindNearestIndex(position, page => Equals(page.Item, item));
	}

	int FindNearestIndex(int position, Func<RealizedPage, bool> matches)
	{
		if (matches(_pages[position]))
			return position;

		int nearest = -1;
		int nearestDistance = int.MaxValue;
		for (int i = 0; i < _pages.Count; i++)
		{
			int distance = Math.Abs(i - position);
			if (distance < nearestDistance && matches(_pages[i]))
			{
				nearest = i;
				nearestDistance = distance;
			}
		}
		return nearest;
	}

	Gtk.Widget CreateRealizedPageWidget(View mauiView)
	{
		var nativeWidget = (Gtk.Widget)mauiView.ToPlatform(MauiContext!);
		Platform.GtkLayoutPanel.MarkExternallyManaged(nativeWidget);
		nativeWidget.SetHexpand(true);
		nativeWidget.SetVexpand(true);

		var logger = MauiContext!.Services.GetService(typeof(Microsoft.Extensions.Logging.ILoggerFactory)) is
			Microsoft.Extensions.Logging.ILoggerFactory factory ? factory.CreateLogger(GetType().FullName!) : null;
		_itemAllocations[nativeWidget] = new Platform.GtkAllocationObserver(nativeWidget, (width, height) =>
			ArrangeRealizedPage(mauiView, nativeWidget, width, height), logger);

		return nativeWidget;
	}

	void ArrangeRealizedPage(View mauiView, Gtk.Widget nativeWidget, int width, int height)
	{
		if (width <= 0 || height <= 0)
			return;
		var generation = LayoutGeneration;
		mauiView.InvalidateMeasure();
		if (generation != LayoutGeneration || !_itemAllocations.ContainsKey(nativeWidget))
			return;
		var view = (IView)mauiView;
		view.Measure(width, height);
		if (generation != LayoutGeneration || !_itemAllocations.ContainsKey(nativeWidget))
			return;
		view.Arrange(new Rect(0, 0, width, height));
		if (generation == LayoutGeneration && _itemAllocations.ContainsKey(nativeWidget))
			nativeWidget.SetSizeRequest(-1, -1);
	}

	void ArrangeCurrentPageIfReady(Size? containerSize = null)
	{
		var activeView = GetCurrentPageView();
		if (activeView == null || activeView.Handler?.PlatformView is not Gtk.Widget nativeWidget)
			return;

		int w = _stack?.GetAllocatedWidth() ?? 0;
		int h = _stack?.GetAllocatedHeight() ?? 0;
		if ((w <= 0 || h <= 0) && containerSize is { Width: > 0, Height: > 0 } size && VirtualView is CarouselView cv)
		{
			var insets = cv.PeekAreaInsets;
			w = Math.Max(0, (int)(size.Width - insets.HorizontalThickness));
			h = Math.Max(0, (int)(size.Height - insets.VerticalThickness));
		}
		if (w > 0 && h > 0)
			ArrangeRealizedPage(activeView, nativeWidget, w, h);
	}

	View? GetCurrentPageView()
	{
		if (_pages.Count == 0)
			return null;
		int pos = Math.Clamp(_currentPosition, 0, _pages.Count - 1);
		return _pages[pos].View;
	}

	static Gtk.Widget CreateFallbackPage(object? item)
	{
		var card = Gtk.Box.New(Gtk.Orientation.Vertical, 4);
		card.SetVexpand(true);
		card.SetHexpand(true);
		card.SetHalign(Gtk.Align.Fill);
		card.SetValign(Gtk.Align.Center);

		var label = Gtk.Label.New(item?.ToString() ?? string.Empty);
		label.SetWrap(true);
		label.SetHalign(Gtk.Align.Center);
		label.SetValign(Gtk.Align.Center);
		label.SetHexpand(true);
		card.Append(label);
		return card;
	}

	void ClearRealizedItems()
	{
		foreach (var observer in _itemAllocations.Values)
			observer.Dispose();
		_itemAllocations.Clear();

		if (_stack != null)
		{
			while (_stack.GetFirstChild() is Gtk.Widget child)
				_stack.Remove(child);
		}

		foreach (var page in _pages)
			ReleasePageView(page);
		_pages.Clear();
	}

	void DisposePage(RealizedPage page)
	{
		if (_itemAllocations.Remove(page.Widget, out var observer))
			observer.Dispose();
		_stack?.Remove(page.Widget);
		ReleasePageView(page);
	}

	static void ReleasePageView(RealizedPage page)
	{
		if (page.View is not { } view)
			return;
		page.Owner.RemoveLogicalChild(view);
		view.DisconnectHandlers();
	}

	void SyncCurrentItem(CarouselView cv, int pos)
	{
		object? target = pos >= 0 && pos < _pages.Count ? _pages[pos].Item : null;
		if (_suppressSelectionWrites || ReferenceEquals(cv.CurrentItem, target))
			return;

		_updatingCurrentItem = true;
		try
		{
			((IElementController)cv).SetValueFromRenderer(CarouselView.CurrentItemProperty, target!);
		}
		finally
		{
			_updatingCurrentItem = false;
		}
	}

	void ShowCurrentPage(bool animate = true)
	{
		if (_stack == null || _pages.Count == 0) return;
		int pos = Math.Clamp(_currentPosition, 0, _pages.Count - 1);
		if (animate)
			_stack.SetVisibleChildName(_pages[pos].Name);
		else
			_stack.SetVisibleChildFull(_pages[pos].Name, Gtk.StackTransitionType.None);
		ArrangeCurrentPageIfReady();
	}
}
