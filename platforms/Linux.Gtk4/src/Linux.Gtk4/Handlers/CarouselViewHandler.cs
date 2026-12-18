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
	int _nextPageId;
	readonly Platform.GtkUiThread _uiThread = new();
	NotifyCollectionChangedEventHandler? _collectionChangedHandler;

	// Bumped when the subscription is replaced or dropped, so a late notification is ignored.
	int _subscription;
	// Bumped whenever the realized pages are discarded or the handler disconnects, so a reconcile that
	// was interrupted by app code knows its work is stale.
	int _epoch;
	// Set by every notification (from any thread); a reconcile clears it before reading the source.
	int _dirty;
	int _reconcileScheduled;
	bool _reconciling;
	bool _publishing;
	bool _publishAgain;
	int _publishPostedForEpoch = -1;
	bool _echoingPosition;
	bool _echoingItem;
	int _echoPosition;
	object? _echoItem;
	SelectionRequest? _pendingRequest;

	static readonly object NullItemKey = new();

	/// <summary>A Position or CurrentItem value requested while a reconcile was running.</summary>
	readonly record struct SelectionRequest(bool IsItem, int Position, object? Item);

	sealed class RealizedPage(CarouselView owner, string name, object? item, View? view, Gtk.Widget widget)
	{
		public CarouselView Owner { get; } = owner;
		public string Name { get; } = name;
		public object? Item { get; set; } = item;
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
		ReconcileIfDirty();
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
			SelectIndex(newPos, animate: true);
			PublishSelection(cv);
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
				// The closure carries its subscription number: once the source is swapped or the handler
				// disconnects, a notification the old source is still delivering is ignored.
				int subscription = handler._subscription;
				handler._collectionChangedHandler = (_, _) => handler.OnCollectionChanged(subscription);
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

	void UnhookCollectionChanged()
	{
		if (_observedCollection != null && _collectionChangedHandler != null)
			_observedCollection.CollectionChanged -= _collectionChangedHandler;
		_observedCollection = null;
		_collectionChangedHandler = null;
		Interlocked.Increment(ref _subscription);
		Interlocked.Increment(ref _epoch);
	}

	/// <summary>
	/// A notification only says that the source changed; it is never replayed. The realized pages are
	/// reconciled against the source itself on the GTK thread.
	/// </summary>
	void OnCollectionChanged(int subscription)
	{
		if (subscription != Volatile.Read(ref _subscription))
			return;

		Interlocked.Exchange(ref _dirty, 1);
		if (_uiThread.IsCurrent)
		{
			// A running reconcile sees the flag and goes around again.
			if (!_reconciling)
				Reconcile();
		}
		else if (Interlocked.Exchange(ref _reconcileScheduled, 1) == 0)
		{
			_uiThread.Post(() =>
			{
				Volatile.Write(ref _reconcileScheduled, 0);
				ReconcileIfDirty();
			});
		}
	}

	/// <returns>True when a selection requested during the reconcile was applied.</returns>
	bool ReconcileIfDirty(bool fromMapping = false)
	{
		if (Volatile.Read(ref _dirty) == 0 || _reconciling || !_uiThread.IsCurrent)
			return false;
		return Reconcile(fromMapping);
	}

	public static void MapPosition(CarouselViewHandler handler, IView view)
	{
		if (view is not CarouselView cv) return;
		// The echo of our own write: the page it describes is already shown. A listener that changed
		// Position in response is not an echo, and gets through.
		if (handler._echoingPosition && cv.Position == handler._echoPosition)
			return;
		if (handler._reconciling)
		{
			handler._pendingRequest = new SelectionRequest(false, cv.Position, null);
			return;
		}
		if (handler.ReconcileIfDirty(fromMapping: true))
			return;

		if (handler._pages.Count == 0)
		{
			handler._currentPosition = cv.Position;
			return;
		}

		int newPos = Math.Clamp(cv.Position, 0, handler._pages.Count - 1);
		handler.SelectIndex(newPos, animate: true);
		handler.PublishSelection(cv, nameof(CarouselView.Position));
	}

	public static void MapCurrentItem(CarouselViewHandler handler, IView view)
	{
		if (view is not CarouselView cv) return;
		if (handler._echoingItem && ReferenceEquals(cv.CurrentItem, handler._echoItem))
			return;
		if (handler._reconciling)
		{
			handler._pendingRequest = new SelectionRequest(true, 0, cv.CurrentItem);
			return;
		}
		if (handler.ReconcileIfDirty(fromMapping: true))
			return;
		if (handler._pages.Count == 0) return;
		if (cv.CurrentItem == null)
		{
			// Clearing CurrentItem isn't reverted, but Position must still match the shown page.
			int shown = Math.Clamp(handler._currentPosition, 0, handler._pages.Count - 1);
			if (cv.Position != shown)
				handler.WritePosition(cv, shown);
			return;
		}

		int idx = handler.FindNearestItemIndex(cv.CurrentItem, cv.Position);
		if (idx >= 0)
			handler.SelectIndex(idx, animate: true);

		// An item that isn't in the source is reverted to the actual selection once this set returns.
		handler.PublishSelection(cv, nameof(CarouselView.CurrentItem));
	}

	/// <summary>Shows the page at <paramref name="index"/> without publishing Position or CurrentItem.</summary>
	void SelectIndex(int index, bool animate)
	{
		if (_pages.Count == 0)
			return;

		index = Math.Clamp(index, 0, _pages.Count - 1);
		if (animate && index != _currentPosition && _stack != null)
		{
			bool forward = index > _currentPosition;
			_stack.SetTransitionType(_isVertical
				? (forward ? Gtk.StackTransitionType.SlideUp : Gtk.StackTransitionType.SlideDown)
				: (forward ? Gtk.StackTransitionType.SlideLeft : Gtk.StackTransitionType.SlideRight));
		}
		_currentPosition = index;
		ShowCurrentPage(animate);
	}

	/// <summary>
	/// Makes Position and CurrentItem agree with the page that is shown. A value that the app set on
	/// <paramref name="settingProperty"/> and that needs correcting is written back after that set has
	/// returned instead of nested inside it. Listeners that change the selection in response are honored:
	/// the loop re-reads the shown page after every write.
	/// </summary>
	void PublishSelection(CarouselView cv, string? settingProperty = null)
	{
		if (_publishing)
		{
			_publishAgain = true;
			return;
		}

		_publishing = true;
		try
		{
			for (int attempt = 0; attempt < 6; attempt++)
			{
				_publishAgain = false;
				int pos = ShownIndex();
				object? item = pos >= 0 ? _pages[pos].Item : null;

				// App code runs on every write below. If it changed the selection, start over from the live
				// selection instead of writing the values read before it ran.
				if (pos >= 0 && cv.Position != pos)
				{
					if (settingProperty == nameof(CarouselView.Position))
						PostPublish();
					else
						WritePosition(cv, pos);
					if (_publishAgain || ShownIndex() != pos)
						continue;
				}
				if (!ReferenceEquals(cv.CurrentItem, item))
				{
					if (settingProperty == nameof(CarouselView.CurrentItem))
						PostPublish();
					else
						WriteItem(cv, item);
					if (_publishAgain || ShownIndex() != pos)
						continue;
				}
				break;
			}
		}
		finally
		{
			_publishing = false;
		}
	}

	int ShownIndex() => _pages.Count == 0 ? -1 : Math.Clamp(_currentPosition, 0, _pages.Count - 1);

	void WritePosition(CarouselView cv, int position)
	{
		(_echoingPosition, _echoPosition) = (true, position);
		try
		{
			((IElementController)cv).SetValueFromRenderer(CarouselView.PositionProperty, position);
		}
		finally
		{
			_echoingPosition = false;
		}
	}

	void WriteItem(CarouselView cv, object? item)
	{
		(_echoingItem, _echoItem) = (true, item);
		try
		{
			((IElementController)cv).SetValueFromRenderer(CarouselView.CurrentItemProperty, item!);
		}
		finally
		{
			_echoingItem = false;
			_echoItem = null;
		}
	}

	/// <summary>Posts a publish for the current pages; a post left over from earlier pages doesn't count.</summary>
	void PostPublish()
	{
		int epoch = _epoch;
		if (_publishPostedForEpoch == epoch)
			return;

		_publishPostedForEpoch = epoch;
		_uiThread.Post(() =>
		{
			if (_publishPostedForEpoch == epoch)
				_publishPostedForEpoch = -1;
			if (epoch == _epoch && !_reconciling && VirtualView is CarouselView cv)
				PublishSelection(cv);
		});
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

	/// <summary>Discards every realized page and builds them again from the source.</summary>
	void PopulateItems(CarouselView cv)
	{
		if (_stack == null) return;

		ClearRealizedItems();
		_populatedItemsSource = cv.ItemsSource;
		_populatedItemTemplate = cv.ItemTemplate;
		_isPopulated = true;
		Interlocked.Exchange(ref _dirty, 1);
		Reconcile();
	}

	/// <summary>
	/// Brings the realized pages in line with the source by item identity: pages for items that are still
	/// there keep their views and state, templates are realized only for new items, and pages whose items
	/// are gone are released. Notifications are never replayed, so the source can change again, on any
	/// thread, while this runs.
	/// </summary>
	/// <returns>True when a selection requested while reconciling was applied.</returns>
	bool Reconcile(bool fromMapping = false)
	{
		if (_reconciling)
			return false;
		if (VirtualView is not CarouselView cv || _stack == null || !_isPopulated)
		{
			Interlocked.Exchange(ref _dirty, 0);
			return false;
		}

		_reconciling = true;
		bool applied;
		try
		{
			for (int round = 0; round < 8; round++)
			{
				int epoch = _epoch;
				Interlocked.Exchange(ref _dirty, 0);
				bool completed = ReconcileOnce(cv, epoch);
				if (Volatile.Read(ref _dirty) == 0 || (!completed && epoch == _epoch))
					break;
			}
		}
		finally
		{
			_reconciling = false;
		}

		applied = ApplyPendingRequest(cv);
		if (Volatile.Read(ref _dirty) == 1)
			_uiThread.Post(() => ReconcileIfDirty());
		if (fromMapping)
		{
			if (applied)
				PostPublish();
		}
		else if (_isPopulated)
		{
			PublishSelection(cv);
		}
		return applied;
	}

	bool ApplyPendingRequest(CarouselView cv)
	{
		if (_pendingRequest is not { } request)
			return false;

		_pendingRequest = null;
		if (_pages.Count == 0)
			return true;

		int index = request.IsItem
			? (request.Item == null ? -1 : FindNearestItemIndex(request.Item, cv.Position))
			: request.Position;
		if (index >= 0)
			SelectIndex(index, animate: true);
		return true;
	}

	/// <returns>False when app code disconnected or reset the carousel and the work was abandoned.</returns>
	bool ReconcileOnce(CarouselView cv, int epoch)
	{
		if (TrySnapshot(cv.ItemsSource) is not { } snapshot)
			return true;

		var matched = MatchPages(snapshot);
		var created = new List<RealizedPage>();

		bool IsCurrent() => epoch == Volatile.Read(ref _epoch) && ReferenceEquals(VirtualView, cv);
		bool Abandon()
		{
			foreach (var page in created)
				ReleaseUnattached(page);
			return false;
		}

		// Template realization, logical parenting and binding run app code that may disconnect the handler
		// or change the source, so nothing is committed until all of it has returned.
		for (int i = 0; i < matched.Length; i++)
		{
			if (matched[i] != null)
				continue;
			var page = CreatePage(cv, snapshot[i]);
			created.Add(page);
			matched[i] = page;
			if (!IsCurrent())
				return Abandon();
		}

		var oldPages = _pages.ToList();
		var newPages = matched.Select(page => page!).ToList();
		var kept = new HashSet<RealizedPage>(newPages);
		var removed = oldPages.Where(page => !kept.Contains(page)).ToList();
		int previousIndex = oldPages.Count == 0 ? -1 : Math.Clamp(_currentPosition, 0, oldPages.Count - 1);
		var previous = previousIndex < 0 ? null : oldPages[previousIndex];

		foreach (var page in created)
			_stack!.AddNamed(page.Widget, page.Name);
		_pages.Clear();
		_pages.AddRange(newPages);

		RealizedPage? selected;
		if (previous == null)
		{
			int initial = _pages.Count == 0 ? -1 : cv.CurrentItem == null ? -1 : FindNearestItemIndex(cv.CurrentItem, cv.Position);
			selected = _pages.Count == 0 ? null : _pages[initial >= 0 ? initial : Math.Clamp(cv.Position, 0, _pages.Count - 1)];
		}
		else if (kept.Contains(previous))
		{
			selected = previous;
		}
		else
		{
			selected = SuccessorOfRemovedSelection(oldPages, previousIndex, kept);
		}

		_currentPosition = selected == null ? 0 : _pages.IndexOf(selected);
		if (selected != null && !ReferenceEquals(selected, previous))
		{
			// Neither the first page that GTK picks on its own nor a removed selection should animate.
			_stack!.SetVisibleChildFull(selected.Name, Gtk.StackTransitionType.None);
		}

		foreach (var page in removed)
			DetachPage(page);

		// Layout runs app code (MeasureOverride) that may disconnect the carousel. Everything above is
		// already committed, so the pages that were removed are still released below either way.
		if (selected != null && !ReferenceEquals(selected, previous))
			ArrangeCurrentPageIfReady();
		foreach (var page in removed)
			ReleasePageView(page);
		return true;
	}

	/// <summary>The page now where the removed selection was: the one after the nearest surviving predecessor.</summary>
	RealizedPage? SuccessorOfRemovedSelection(List<RealizedPage> oldPages, int removedIndex, HashSet<RealizedPage> kept)
	{
		if (_pages.Count == 0)
			return null;

		for (int i = removedIndex - 1; i >= 0; i--)
		{
			if (kept.Contains(oldPages[i]))
				return _pages[Math.Min(_pages.IndexOf(oldPages[i]) + 1, _pages.Count - 1)];
		}
		return _pages[0];
	}

	/// <summary>
	/// Matches existing pages to the snapshot by reference, duplicates in order. An item that merely
	/// compares equal is a different item and may need another template, so it gets a new page. Boxed
	/// value types are the exception: every enumeration boxes them anew, and equal values are
	/// interchangeable.
	/// </summary>
	RealizedPage?[] MatchPages(List<object?> snapshot)
	{
		var matched = new RealizedPage?[snapshot.Count];
		if (_pages.Count == 0)
			return matched;

		var byReference = new Dictionary<object, Queue<RealizedPage>>(ReferenceEqualityComparer.Instance);
		foreach (var page in _pages)
			Enqueue(byReference, page.Item ?? NullItemKey, page);

		var used = new HashSet<RealizedPage>();
		for (int i = 0; i < snapshot.Count; i++)
		{
			if (byReference.TryGetValue(snapshot[i] ?? NullItemKey, out var queue) && queue.Count > 0)
			{
				matched[i] = queue.Dequeue();
				used.Add(matched[i]!);
			}
		}

		var byValue = new Dictionary<object, Queue<RealizedPage>>();
		foreach (var page in _pages.Where(page => !used.Contains(page) && page.Item?.GetType().IsValueType == true))
			Enqueue(byValue, page.Item!, page);

		for (int i = 0; i < snapshot.Count; i++)
		{
			if (matched[i] != null || snapshot[i] is not { } item || !item.GetType().IsValueType)
				continue;
			if (byValue.TryGetValue(item, out var queue) && queue.Count > 0)
			{
				matched[i] = queue.Dequeue();
				matched[i]!.Item = item;
			}
		}
		return matched;

		static void Enqueue(Dictionary<object, Queue<RealizedPage>> map, object key, RealizedPage page)
		{
			if (!map.TryGetValue(key, out var queue))
				map[key] = queue = new Queue<RealizedPage>();
			queue.Enqueue(page);
		}
	}

	/// <summary>Copies the source; null when it keeps changing underneath the enumeration.</summary>
	static List<object?>? TrySnapshot(object? source)
	{
		if (source is not IEnumerable items)
			return new List<object?>();

		for (int attempt = 0; attempt < 5; attempt++)
		{
			try
			{
				var list = new List<object?>();
				foreach (var item in items)
					list.Add(item);
				return list;
			}
			catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
			{
			}
		}

		Console.WriteLine("[CarouselView] ItemsSource kept changing while it was read; the next change will retry.");
		return null;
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
					realizedView = mauiView;
					cv.AddLogicalChild(mauiView);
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
		Interlocked.Increment(ref _epoch);
		_pendingRequest = null;
		foreach (var observer in _itemAllocations.Values)
			observer.Dispose();
		_itemAllocations.Clear();

		if (_stack != null)
		{
			while (_stack.GetFirstChild() is Gtk.Widget child)
				_stack.Remove(child);
		}

		var pages = _pages.ToList();
		_pages.Clear();
		foreach (var page in pages)
			ReleasePageView(page);
	}

	/// <summary>Takes a page out of the stack; its view is released separately.</summary>
	void DetachPage(RealizedPage page)
	{
		if (_itemAllocations.Remove(page.Widget, out var observer))
			observer.Dispose();
		// A disconnect while layout ran may have removed it already.
		if (_stack != null && ReferenceEquals(page.Widget.GetParent(), _stack))
			_stack.Remove(page.Widget);
	}

	/// <summary>Releases a page that was realized but never added to the stack.</summary>
	void ReleaseUnattached(RealizedPage page)
	{
		if (_itemAllocations.Remove(page.Widget, out var observer))
			observer.Dispose();
		ReleasePageView(page);
	}

	static void ReleasePageView(RealizedPage page)
	{
		if (page.View is not { } view)
			return;
		page.Owner.RemoveLogicalChild(view);
		view.DisconnectHandlers();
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
