using System.Collections;
using System.Collections.Specialized;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Handlers;
using Microsoft.Maui.Platform;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

/// <summary>
/// CarouselView handler that lays its realized pages out side by side in a clipped strip and slides the
/// strip to the selected page. PeekAreaInsets narrow each page along the scroll axis so the neighbours show
/// in the insets. Navigation via swipe gesture, programmatic Position/CurrentItem changes, or IndicatorView.
/// </summary>
public class CarouselViewHandler : GtkViewHandler<IView, Gtk.Box>
{
	const double MinimumSwipeVelocity = 50;
	const long SlideDurationMicroseconds = 250_000;

	Platform.GtkLayoutPanel? _strip;
	Platform.GtkAllocationObserver? _viewportObserver;
	ItemsLayout? _observedLayout;
	Gtk.GestureSwipe? _swipeGesture;
	readonly List<RealizedPage> _pages = new();
	readonly Dictionary<Gtk.Widget, Platform.GtkAllocationObserver> _itemAllocations = new();
	INotifyCollectionChanged? _observedCollection;
	object? _populatedItemsSource;
	DataTemplate? _populatedItemTemplate;
	bool _isPopulated;
	int _currentPosition;
	bool _isVertical;
	double _itemSpacing;
	double _viewportWidth;
	double _viewportHeight;
	// The page index shown at the leading inset, fractional while a slide runs.
	double _scroll;
	uint _slideTick;
	double _slideFrom;
	double _slideTo;
	double _slideTarget;
	long _slideStart;
	// What a slide is relative to, so it can follow the pages when the collection changes under it.
	RealizedPage? _slideAnchor;
	double _slideAnchorOffset;
	double _slideEased;
	int _slideDirection;
	View? _arrangingView;
	bool _layoutPosted;
	bool _placing;
	// Bumped whenever the realized pages are replaced, so a layout pass that was suspended in app code knows.
	int _pagesVersion;
	RealizedPage? _focusRequestedPage;
	// Focus was taken from a page that a layout hid; it goes to the shown page once that can have it.
	bool _focusStranded;
	// Until the first layout every page is shown, and the focus GTK gives the window's first control isn't a request.
	bool _hasLaidOut;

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

	sealed class RealizedPage(CarouselView owner, object? item, View? view, Gtk.Widget content)
	{
		public CarouselView Owner { get; } = owner;
		public object? Item { get; set; } = item;
		public View? View { get; } = view;
		/// <summary>The item's own widget.</summary>
		public Gtk.Widget Content { get; } = content;
		/// <summary>
		/// What the strip places. The item's view arranges itself in its parent, and a GtkLayoutPanel parent
		/// would take that as a new position, so a plain box sits between the two.
		/// </summary>
		public Gtk.Widget Widget { get; } = CreatePageHost(content);
		public (int Width, int Height) PlacedSize { get; set; }
		/// <summary>The item's layout was invalidated since it was last arranged.</summary>
		public bool Stale { get; set; }
		public EventHandler? Invalidated { get; set; }
		public Gtk.EventControllerFocus? FocusController { get; set; }
		/// <summary>A picture of this page, where a two-item loop shows the other item a second time.</summary>
		public Gtk.Picture? Ghost { get; set; }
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
			[nameof(IView.FlowDirection)] = MapFlowDirection,
		};

	public CarouselViewHandler() : base(Mapper) { }

	protected override Gtk.Box CreatePlatformView()
	{
		var outer = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
		outer.SetVexpand(true);
		outer.SetHexpand(true);
		outer.SetOverflow(Gtk.Overflow.Hidden);

		_strip = Platform.GtkLayoutPanel.NewWithProperties([]);
		_strip.IsExternallyManaged = true;
		_strip.SetOverflow(Gtk.Overflow.Hidden);

		outer.Append(_strip);
		return outer;
	}

	protected override void ConnectHandler(Gtk.Box platformView)
	{
		base.ConnectHandler(platformView);

		_swipeGesture = Gtk.GestureSwipe.New();
		_swipeGesture.OnSwipe += OnSwipe;
		platformView.AddController(_swipeGesture);

		if (_strip != null)
		{
			_viewportObserver = new Platform.GtkAllocationObserver(_strip, (width, height) =>
			{
				(_viewportWidth, _viewportHeight) = (width, height);
				LayoutPages();
			}, null);
		}
	}

	protected override void DisconnectHandler(Gtk.Box platformView)
	{
		UnhookCollectionChanged();
		UnhookItemsLayout();
		_viewportObserver?.Dispose();
		_viewportObserver = null;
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

		bool forward = (velocity < 0) != IsMirrored(cv);
		int newPos = forward ? _currentPosition + 1 : _currentPosition - 1;

		if (cv.Loop)
			newPos = ((newPos % _pages.Count) + _pages.Count) % _pages.Count;
		else
			newPos = Math.Clamp(newPos, 0, _pages.Count - 1);

		if (newPos != _currentPosition)
		{
			SelectIndex(newPos, animate: true, forward ? 1 : -1);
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
	void SelectIndex(int index, bool animate, int direction = 0)
	{
		if (_pages.Count == 0)
			return;

		index = Math.Clamp(index, 0, _pages.Count - 1);
		int previous = _currentPosition;
		_currentPosition = index;
		ScrollToCurrentPage(animate && index != previous, direction, index > previous ? 1 : -1);
		if (_slideTick == 0 && index != previous)
			SettleFocus();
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
		handler.UnhookItemsLayout();
		if (cv.ItemsLayout is ItemsLayout layout)
		{
			handler._observedLayout = layout;
			layout.PropertyChanged += handler.OnItemsLayoutPropertyChanged;
		}
		handler.ApplyItemsLayout(cv);
	}

	void OnItemsLayoutPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
	{
		if (VirtualView is CarouselView cv)
			ApplyItemsLayout(cv);
	}

	void UnhookItemsLayout()
	{
		if (_observedLayout != null)
			_observedLayout.PropertyChanged -= OnItemsLayoutPropertyChanged;
		_observedLayout = null;
	}

	void ApplyItemsLayout(CarouselView cv)
	{
		var linear = cv.ItemsLayout as LinearItemsLayout;
		_isVertical = linear?.Orientation == ItemsLayoutOrientation.Vertical;
		_itemSpacing = linear?.ItemSpacing ?? 0;
		PlatformView?.QueueResize();
		LayoutPages();
	}

	public static void MapPeekAreaInsets(CarouselViewHandler handler, IView view)
	{
		handler.PlatformView?.QueueResize();
		handler.LayoutPages();
	}

	public static void MapLoop(CarouselViewHandler handler, IView view)
	{
		// A slide that wraps travels outside the strip, which only a loop can lay out: settle it on the page.
		if (handler.IsSliding)
		{
			handler.ScrollToCurrentPage(animate: false);
			handler.SettleFocus();
		}
		else
			handler.LayoutPages();
	}

	public static void MapFlowDirection(CarouselViewHandler handler, IView view)
	{
		ViewMapper.UpdateProperty(handler, view, nameof(IView.FlowDirection));
		handler.LayoutPages();
	}

	/// <summary>A horizontal strip is mirrored, with its leading inset on the right, in a right-to-left flow.</summary>
	bool IsMirrored(CarouselView cv)
		=> !_isVertical && ((IVisualElementController)cv).EffectiveFlowDirection.HasFlag(EffectiveFlowDirection.RightToLeft);
	public static void MapIsBounceEnabled(CarouselViewHandler handler, IView view) { }
	public static void MapIsSwipeEnabled(CarouselViewHandler handler, IView view) { }

	public override Size GetDesiredSize(double widthConstraint, double heightConstraint)
	{
		if (VirtualView is not CarouselView cv)
			return base.GetDesiredSize(widthConstraint, heightConstraint);

		IView iview = cv;
		var (peekWidth, peekHeight) = PeekThickness(cv);
		double width = !double.IsNaN(iview.Width) ? iview.Width
			: !double.IsInfinity(widthConstraint) ? widthConstraint
			: 0;
		// The width the carousel ends up with: its request within its minimum and maximum, and no more than the parent
		// offers. Text wraps at that width, so the height is measured there.
		if (!double.IsInfinity(widthConstraint))
			width = Microsoft.Maui.Layouts.LayoutManager.ResolveConstraints(
				widthConstraint, iview.Width, width, iview.MinimumWidth, iview.MaximumWidth);
		double height = !double.IsNaN(iview.Height) ? iview.Height : 0;

		if ((double.IsNaN(iview.Width) && double.IsInfinity(widthConstraint)) || double.IsNaN(iview.Height))
		{
			var activeView = GetCurrentPageView() ?? _pages.Select(p => p.View).FirstOrDefault(v => v != null);
			if (activeView != null)
			{
				var availW = width > 0 ? Math.Max(0, width - peekWidth) : double.PositiveInfinity;
				var availH = height > 0
					? Math.Max(0, height - peekHeight)
					: (double.IsInfinity(heightConstraint) ? double.PositiveInfinity : Math.Max(0, heightConstraint - peekHeight));
				var measured = ((IView)activeView).Measure(availW, availH);
				if (double.IsNaN(iview.Width) && double.IsInfinity(widthConstraint))
					width = measured.Width + peekWidth;
				if (double.IsNaN(iview.Height))
					height = measured.Height + peekHeight;
			}
			else if (_pages.Count > 0)
			{
				// Without an item template the pages are text widgets, whose size the strip doesn't report.
				var content = _pages[Math.Clamp(_currentPosition, 0, _pages.Count - 1)].Content;
				content.MeasureNative(Gtk.Orientation.Horizontal, -1, out _, out var naturalWidth, out _, out _);
				var pageWidth = width > 0 ? (int)Math.Max(0, width - peekWidth) : naturalWidth;
				content.MeasureNative(Gtk.Orientation.Vertical, pageWidth, out _, out var naturalHeight, out _, out _);
				if (double.IsNaN(iview.Width) && double.IsInfinity(widthConstraint))
					width = naturalWidth + peekWidth;
				if (double.IsNaN(iview.Height))
					height = naturalHeight + peekHeight;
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
		LayoutPages(rect.Size);
	}

	/// <summary>Discards every realized page and builds them again from the source.</summary>
	void PopulateItems(CarouselView cv)
	{
		if (_strip == null) return;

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
		if (VirtualView is not CarouselView cv || _strip == null || !_isPopulated)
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
		if (_focusStranded && _slideTick == 0)
			SettleFocus();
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
		{
			_strip!.AddChild(page.Widget);
			AttachFocus(page);
		}
		_pages.Clear();
		_pages.AddRange(newPages);
		_pagesVersion++;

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

		foreach (var page in removed)
			DetachPage(page);

		// Layout runs app code (MeasureOverride) that may disconnect the carousel. Everything above is
		// already committed, so the pages that were removed are still released below either way. Neither the
		// first page nor a replaced selection slides.
		if (_slideTick != 0 && selected != null && ReferenceEquals(selected, previous))
			RetargetSlide(selected);
		else
			ScrollToCurrentPage(animate: false);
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

		var page = new RealizedPage(cv, item, realizedView, pageWidget ?? CreateFallbackPage(item));
		if (realizedView != null)
		{
			page.Invalidated = (_, _) => OnPageInvalidated(page);
			realizedView.MeasureInvalidated += page.Invalidated;
		}
		return page;
	}

	/// <summary>
	/// An item's layout changed. Its size here doesn't, so nothing else would arrange it again: mark it
	/// and lay the strip out once the change has finished.
	/// </summary>
	void OnPageInvalidated(RealizedPage page)
	{
		// Arranging a page invalidates its own view on purpose; another page's invalidation is a real change.
		if (ReferenceEquals(_arrangingView, page.View))
			return;

		page.Stale = true;
		if (_layoutPosted)
			return;

		_layoutPosted = true;
		_uiThread.Post(() =>
		{
			_layoutPosted = false;
			LayoutPages();
		});
	}

	void AttachFocus(RealizedPage page)
	{
		page.FocusController = Gtk.EventControllerFocus.New();
		page.FocusController.OnEnter += OnPageFocusEnter;
		page.Widget.AddController(page.FocusController);
	}

	void DetachFocus(RealizedPage page)
	{
		if (page.FocusController == null)
			return;

		page.FocusController.OnEnter -= OnPageFocusEnter;
		page.Widget.RemoveController(page.FocusController);
		page.FocusController = null;
	}

	/// <summary>
	/// Tab can reach a control in the sliver of a neighbouring page. That page comes into view instead of
	/// keeping a focused control that is mostly clipped. GTK also moves focus on its own when the page that
	/// had it is hidden by a slide or a layout pass; that is not a request to go back.
	/// </summary>
	void OnPageFocusEnter(Gtk.EventControllerFocus sender, EventArgs args)
	{
		if (!_hasLaidOut || _reconciling || _placing || VirtualView is not CarouselView cv)
			return;

		var host = sender.GetWidget()?.Handle.DangerousGetHandle();
		int index = _pages.FindIndex(page => page.Widget.Handle.DangerousGetHandle() == host);
		if (index < 0 || index == _currentPosition)
			return;

		// Focus asked for while a slide runs is looked at once it has settled.
		if (_slideTick != 0)
			_focusRequestedPage = _pages[index];
		else
		{
			SelectIndex(index, animate: true);
			PublishSelection(cv);
		}
	}

	/// <summary>
	/// Keeps keyboard focus out of a page that is only a clipped neighbour. Focus that was asked for in a page
	/// during the slide takes the carousel there, as when idle. Otherwise the page that had focus was left
	/// behind by a selection, and focus goes to the shown page.
	/// </summary>
	void SettleFocus()
	{
		if (_strip == null || _pages.Count == 0 || _reconciling || VirtualView is not CarouselView cv)
			return;

		var requested = _focusRequestedPage;
		_focusRequestedPage = null;
		var holder = PageHoldingFocus();
		int shown = ShownIndex();
		if (holder == null)
		{
			// Focus the carousel took from a hidden page is only given back while nobody else has asked for it.
			if (_focusStranded && FocusIsUnclaimed())
				GiveFocusToShownPage(shown);
			else
				_focusStranded = false;
			return;
		}

		_focusStranded = false;
		int holderIndex = _pages.IndexOf(holder);
		if (holderIndex == shown)
			return;

		if (ReferenceEquals(requested, holder))
		{
			SelectIndex(holderIndex, animate: true);
			PublishSelection(cv);
		}
		else
		{
			GiveFocusToShownPage(shown);
		}
	}

	/// <summary>True when no control has focus, or focus is on the carousel itself rather than in one of its pages.</summary>
	bool FocusIsUnclaimed()
	{
		var focus = (_strip?.GetRoot() as Gtk.Window)?.GetFocus();
		return focus == null || PlatformView is { } outer
			&& (focus.IsAncestor(outer) || focus.Handle.DangerousGetHandle() == outer.Handle.DangerousGetHandle());
	}

	void GiveFocusToShownPage(int shown)
	{
		var host = _pages[shown].Widget;
		if (!host.GetMapped())
			return;

		_focusStranded = false;
		if (!host.ChildFocus(Gtk.DirectionType.TabForward))
			(_strip?.GetRoot() as Gtk.Window)?.SetFocus(null);
	}

	/// <summary>
	/// Takes focus out of a page before it is hidden. Left to GTK, the focus moves to another page some time
	/// after the layout, and that move can't be told apart from a key press or a request.
	/// </summary>
	void ReleaseFocusFrom(RealizedPage page)
	{
		var window = _strip?.GetRoot() as Gtk.Window;
		var focus = window?.GetFocus();
		if (focus == null || !(focus.IsAncestor(page.Widget) || focus.Handle.DangerousGetHandle() == page.Widget.Handle.DangerousGetHandle()))
			return;

		window!.SetFocus(null);
		_focusStranded = true;
	}

	RealizedPage? PageHoldingFocus()
	{
		for (var widget = (_strip?.GetRoot() as Gtk.Window)?.GetFocus(); widget != null; widget = widget.GetParent())
		{
			var handle = widget.Handle.DangerousGetHandle();
			var page = _pages.FirstOrDefault(page => page.Widget.Handle.DangerousGetHandle() == handle);
			if (page != null)
				return page;
		}
		return null;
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

	/// <returns>False when the page was removed or the carousel disconnected while app layout code ran.</returns>
	bool ArrangeRealizedPage(View mauiView, Gtk.Widget nativeWidget, int width, int height)
	{
		if (width <= 0 || height <= 0)
			return false;
		var generation = LayoutGeneration;
		var previousArranging = _arrangingView;
		_arrangingView = mauiView;
		try
		{
			mauiView.InvalidateMeasure();
			if (generation != LayoutGeneration || !_itemAllocations.ContainsKey(nativeWidget))
				return false;
			var view = (IView)mauiView;
			view.Measure(width, height);
			if (generation != LayoutGeneration || !_itemAllocations.ContainsKey(nativeWidget))
				return false;
			view.Arrange(new Rect(0, 0, width, height));
			if (generation != LayoutGeneration || !_itemAllocations.ContainsKey(nativeWidget))
				return false;
			nativeWidget.SetSizeRequest(-1, -1);
			return true;
		}
		finally
		{
			_arrangingView = previousArranging;
		}
	}

	/// <summary>The PeekAreaInsets that narrow a page along each axis; only the scroll axis counts.</summary>
	(double Width, double Height) PeekThickness(CarouselView cv)
		=> _isVertical ? (0, cv.PeekAreaInsets.VerticalThickness) : (cv.PeekAreaInsets.HorizontalThickness, 0);

	/// <summary>
	/// Places every page in the strip at its distance from the shown page. Like iOS and Android, each page is
	/// the carousel's size minus the leading and trailing PeekAreaInsets on the scroll axis, items are
	/// ItemSpacing apart, and the shown page rests at the leading inset so the neighbours show in the insets.
	/// With Loop the neighbours wrap around. Only pages that reach into the viewport are shown, and a page that
	/// comes into view is arranged first, so it is never painted unarranged.
	/// </summary>
	void LayoutPages(Size? fallbackViewport = null)
	{
		if (_strip == null || _pages.Count == 0 || VirtualView is not CarouselView cv)
			return;

		double width = _strip.GetAllocatedWidth();
		double height = _strip.GetAllocatedHeight();
		if (width <= 0 || height <= 0)
			(width, height) = fallbackViewport is { Width: > 0, Height: > 0 } size ? (size.Width, size.Height) : (_viewportWidth, _viewportHeight);
		if (width <= 0 || height <= 0)
			return;

		var insets = cv.PeekAreaInsets;
		double lead = _isVertical ? insets.Top : insets.Left;
		double trail = _isVertical ? insets.Bottom : insets.Right;
		double viewportMain = _isVertical ? height : width;
		double itemMain = Math.Max(1, viewportMain - lead - trail);
		double stride = itemMain + _itemSpacing;
		int pageWidth = (int)Math.Round(_isVertical ? width : itemMain);
		int pageHeight = (int)Math.Round(_isVertical ? itemMain : height);

		bool wasPlacing = _placing;
		_placing = true;
		try
		{
			PlacePages(cv, width, height, lead, itemMain, stride, viewportMain, pageWidth, pageHeight);
			_hasLaidOut = true;
		}
		finally
		{
			_placing = wasPlacing;
		}

		if (_focusStranded && _slideTick == 0)
			SettleFocus();
	}

	void PlacePages(CarouselView cv, double width, double height, double lead, double itemMain, double stride,
		double viewportMain, int pageWidth, int pageHeight)
	{
		bool loop = cv.Loop;
		bool mirrored = IsMirrored(cv);
		bool repeatsNeighbour = loop && _pages.Count == 2;
		bool InViewport(double offset) => offset < viewportMain && offset + itemMain > 0;
		(double X, double Y) Position(double offset) => _isVertical ? (0, offset) : (mirrored ? width - offset - itemMain : offset, 0);

		// Placing a page runs app layout code, which can remove pages or disconnect the carousel. A pass that
		// notices stops: whatever changed the pages has already laid them out again.
		int version = _pagesVersion;
		for (int i = 0; i < _pages.Count && version == _pagesVersion; i++)
		{
			var page = _pages[i];
			double relative = OffsetFromShown(i, loop);
			double offset = lead + relative * stride;
			// With two items a loop has to show the other item on both sides, so it is also drawn a second
			// time on the side its own widget isn't.
			double repeatedOffset = lead + (relative > 0 ? relative - 2 : relative + 2) * stride;
			bool repeated = repeatsNeighbour && InViewport(repeatedOffset);
			bool show = (InViewport(offset) || repeated) && (page.View?.IsVisible ?? true);
			if (page.Widget.GetVisible() != show)
			{
				if (!show)
					ReleaseFocusFrom(page);
				page.Widget.SetVisible(show);
			}
			if (show)
			{
				var (x, y) = Position(offset);
				PlacePage(page, x, y, pageWidth, pageHeight, version);
			}

			if (version == _pagesVersion)
			{
				var (repeatX, repeatY) = Position(repeatedOffset);
				PlaceRepeat(page, repeated && show, repeatX, repeatY, pageWidth, pageHeight);
			}
		}
	}

	/// <returns>False when the page was removed or the pages changed while app layout code ran.</returns>
	bool PlacePage(RealizedPage page, double x, double y, int width, int height, int version)
	{
		if (page.PlacedSize == (width, height) && !page.Stale)
		{
			_strip!.MoveChild(page.Widget, x, y);
			return true;
		}

		bool arranged = page.View is not { } view || ArrangeRealizedPage(view, page.Content, width, height);
		// App layout code that ran above may have moved or removed pages; the pass that handled that has
		// already placed this page for where it is now, and what this pass computed is stale.
		if (!arranged || version != _pagesVersion || _strip == null || !ReferenceEquals(page.Widget.GetParent(), _strip))
			return false;

		(page.PlacedSize, page.Stale) = ((width, height), false);
		_strip.SetChildBounds(page.Widget, x, y, width, height);
		return true;
	}

	void PlaceRepeat(RealizedPage page, bool show, double x, double y, int width, int height)
	{
		if (!show)
		{
			RemoveRepeat(page);
			return;
		}

		if (page.Ghost == null)
		{
			page.Ghost = Gtk.Picture.NewForPaintable(Gtk.WidgetPaintable.New(page.Widget));
			page.Ghost.SetCanTarget(false);
			page.Ghost.SetFocusable(false);
			page.Ghost.SetCanShrink(true);
			page.Ghost.SetContentFit(Gtk.ContentFit.Fill);
			_strip!.AddChild(page.Ghost);
		}
		_strip!.SetChildBounds(page.Ghost, x, y, width, height);
	}

	void RemoveRepeat(RealizedPage page)
	{
		if (page.Ghost == null)
			return;

		if (_strip != null && ReferenceEquals(page.Ghost.GetParent(), _strip))
			_strip.RemoveChild(page.Ghost);
		page.Ghost = null;
	}

	/// <summary>How many pages the page at <paramref name="index"/> is after the shown one; negative when before.</summary>
	double OffsetFromShown(int index, bool loop)
	{
		double offset = index - _scroll;
		return loop ? offset - _pages.Count * Math.Ceiling(offset / _pages.Count - 0.5) : offset;
	}

	/// <summary>True while the strip slides to a newly selected page.</summary>
	internal bool IsSliding => _slideTick != 0;

	internal double ScrollPosition => _scroll;

	internal Gtk.Widget? ShownPage => _pages.Count == 0 ? null : _pages[Math.Clamp(_currentPosition, 0, _pages.Count - 1)].Widget;

	/// <summary>Moves the strip to the shown page, sliding there when it can be seen.</summary>
	/// <param name="direction">The way a swipe asked to go: 1 forward, -1 back, 0 the shortest way.</param>
	/// <param name="tieDirection">The way to go when both ways around a loop are equally short.</param>
	void ScrollToCurrentPage(bool animate, int direction = 0, int tieDirection = 1)
	{
		// An auto-sized carousel is as large as its shown page, which has just changed.
		if (VirtualView is IView { } view && (double.IsNaN(view.Width) || double.IsNaN(view.Height)))
			view.InvalidateMeasure();

		StopSliding();
		if (_pages.Count == 0)
		{
			_scroll = 0;
			return;
		}

		int target = Math.Clamp(_currentPosition, 0, _pages.Count - 1);
		double distance = Distance(_scroll, target, direction, tieDirection);
		if (!animate || _strip == null || !_strip.GetMapped() || Math.Abs(distance) < 1e-6)
		{
			_scroll = target;
			LayoutPages();
			return;
		}

		int anchor = (int)Math.Clamp(Math.Round(_scroll), 0, _pages.Count - 1);
		(_slideAnchor, _slideAnchorOffset) = (_pages[anchor], _scroll - anchor);
		// The chosen way round is what a retarget has to keep, whether a swipe or the shortest path picked it.
		(_slideFrom, _slideTo, _slideTarget, _slideStart, _slideEased, _slideDirection) = (_scroll, _scroll + distance, target, 0, 0, Math.Sign(distance));
		_slideTick = _strip.AddTickCallback((_, clock) => OnSlideTick(clock.GetFrameTime()));
	}

	/// <summary>How far the strip travels from <paramref name="from"/> to <paramref name="target"/>.</summary>
	double Distance(double from, int target, int direction, int tieDirection)
	{
		if (VirtualView is not CarouselView { Loop: true })
			return target - from;

		int count = _pages.Count;
		double forward = (target - from) % count;
		if (forward < 0)
			forward += count;
		if (forward < 1e-6)
			return 0;
		if (direction != 0)
			return direction > 0 ? forward : forward - count;
		if (Math.Abs(forward - count / 2.0) < 1e-6)
			return tieDirection >= 0 ? forward : forward - count;
		return forward < count / 2.0 ? forward : forward - count;
	}

	/// <summary>
	/// The collection changed during a slide that is still going to the same page: carry on from the same
	/// place, now that the pages may have different indexes.
	/// </summary>
	void RetargetSlide(RealizedPage selected)
	{
		int target = _pages.IndexOf(selected);
		int anchor = _slideAnchor == null ? -1 : _pages.IndexOf(_slideAnchor);
		double from = anchor >= 0 ? anchor + _slideAnchorOffset : Math.Clamp(_scroll, 0, _pages.Count - 1);
		double distance = Distance(from, target, _slideDirection, 1);
		if (Math.Abs(distance) < 1e-6)
		{
			ScrollToCurrentPage(animate: false);
			return;
		}

		(_slideFrom, _slideTo, _slideTarget) = (from, from + distance, target);
		_slideAnchorOffset = anchor >= 0 ? _slideAnchorOffset : from - Math.Round(from);
		if (anchor < 0)
			_slideAnchor = _pages[(int)Math.Clamp(Math.Round(from), 0, _pages.Count - 1)];
		_scroll = _slideFrom + (_slideTo - _slideFrom) * _slideEased;
		LayoutPages();
	}

	bool OnSlideTick(long frameTime)
	{
		if (_slideTick == 0)
			return false;

		if (_slideStart == 0)
			_slideStart = frameTime;
		double progress = Math.Clamp((double)(frameTime - _slideStart) / SlideDurationMicroseconds, 0, 1);
		bool done = progress >= 1;
		_slideEased = 1 - Math.Pow(1 - progress, 3);
		_scroll = done ? _slideTarget : _slideFrom + (_slideTo - _slideFrom) * _slideEased;
		if (done)
		{
			_slideTick = 0;
			_slideAnchor = null;
		}
		LayoutPages();
		if (done)
			SettleFocus();
		return !done;
	}

	void StopSliding()
	{
		if (_slideTick == 0)
			return;

		_strip?.RemoveTickCallback(_slideTick);
		_slideTick = 0;
		_slideAnchor = null;
	}

	View? GetCurrentPageView()
	{
		if (_pages.Count == 0)
			return null;
		int pos = Math.Clamp(_currentPosition, 0, _pages.Count - 1);
		return _pages[pos].View;
	}

	static Gtk.Widget CreatePageHost(Gtk.Widget content)
	{
		var host = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
		host.SetHexpand(true);
		host.SetVexpand(true);
		host.SetOverflow(Gtk.Overflow.Hidden);
		host.Append(content);
		return host;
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
		StopSliding();
		_scroll = 0;
		foreach (var observer in _itemAllocations.Values)
			observer.Dispose();
		_itemAllocations.Clear();

		if (_strip != null)
		{
			while (_strip.GetFirstChild() is Gtk.Widget child)
				_strip.RemoveChild(child);
		}

		var pages = _pages.ToList();
		_pages.Clear();
		_pagesVersion++;
		_focusRequestedPage = null;
		_focusStranded = false;
		_hasLaidOut = false;
		foreach (var page in pages)
		{
			DetachFocus(page);
			page.Ghost = null;
			ReleasePageView(page);
		}
	}

	/// <summary>Takes a page out of the strip; its view is released separately.</summary>
	void DetachPage(RealizedPage page)
	{
		if (_itemAllocations.Remove(page.Content, out var observer))
			observer.Dispose();
		DetachFocus(page);
		RemoveRepeat(page);
		// A disconnect while layout ran may have removed it already.
		if (_strip != null && ReferenceEquals(page.Widget.GetParent(), _strip))
			_strip.RemoveChild(page.Widget);
	}

	/// <summary>Releases a page that was realized but never added to the strip.</summary>
	void ReleaseUnattached(RealizedPage page)
	{
		if (_itemAllocations.Remove(page.Content, out var observer))
			observer.Dispose();
		ReleasePageView(page);
	}

	static void ReleasePageView(RealizedPage page)
	{
		if (page.View is not { } view)
			return;
		if (page.Invalidated != null)
			view.MeasureInvalidated -= page.Invalidated;
		page.Invalidated = null;
		page.Owner.RemoveLogicalChild(view);
		view.DisconnectHandlers();
	}
}
