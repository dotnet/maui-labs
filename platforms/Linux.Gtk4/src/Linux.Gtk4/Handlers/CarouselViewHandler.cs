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
	readonly List<string> _childNames = new();
	readonly List<object?> _dataItems = new();
	readonly List<(CarouselView Owner, View View)> _realizedViews = new();
	readonly List<View?> _pageViews = new();
	readonly Dictionary<Gtk.Widget, Platform.GtkAllocationObserver> _itemAllocations = new();
	INotifyCollectionChanged? _observedCollection;
	object? _populatedItemsSource;
	DataTemplate? _populatedItemTemplate;
	bool _isPopulated;
	int _currentPosition;
	bool _isVertical;
	bool _updatingPosition;
	bool _updatingCurrentItem;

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
		if (_childNames.Count == 0 || VirtualView is not CarouselView cv || !cv.IsSwipeEnabled)
			return;

		double velocity = _isVertical ? args.VelocityY : args.VelocityX;
		double crossAxisVelocity = _isVertical ? args.VelocityX : args.VelocityY;
		double speed = Math.Abs(velocity);
		if (speed <= MinimumSwipeVelocity || speed <= Math.Abs(crossAxisVelocity))
			return;

		bool forward = velocity < 0;
		int newPos = forward ? _currentPosition + 1 : _currentPosition - 1;

		if (cv.Loop)
			newPos = ((newPos % _childNames.Count) + _childNames.Count) % _childNames.Count;
		else
			newPos = Math.Clamp(newPos, 0, _childNames.Count - 1);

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
				collection.CollectionChanged += handler.OnCollectionChanged;
			}
		}

		if (!handler._isPopulated
			|| !ReferenceEquals(cv.ItemsSource, handler._populatedItemsSource)
			|| !ReferenceEquals(cv.ItemTemplate, handler._populatedItemTemplate))
		{
			handler.PopulateItems(cv);
		}
	}

	void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
	{
		if (VirtualView is CarouselView cv)
			PopulateItems(cv);
	}

	void UnhookCollectionChanged()
	{
		if (_observedCollection != null)
		{
			_observedCollection.CollectionChanged -= OnCollectionChanged;
			_observedCollection = null;
		}
	}

	public static void MapPosition(CarouselViewHandler handler, IView view)
	{
		if (handler._updatingPosition || view is not CarouselView cv) return;
		if (handler._childNames.Count == 0)
		{
			handler._currentPosition = cv.Position;
			return;
		}

		int newPos = Math.Clamp(cv.Position, 0, handler._childNames.Count - 1);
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
		if (cv.CurrentItem == null || handler._dataItems.Count == 0) return;

		int idx = handler.FindNearestItemIndex(cv.CurrentItem, cv.Position);
		if (idx < 0)
			return;
		if (idx == handler._currentPosition)
		{
			handler.SyncCurrentItem(cv, idx);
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
		handler._updatingPosition = true;
		try
		{
			if (cv.Position != idx)
				((IElementController)cv).SetValueFromRenderer(CarouselView.PositionProperty, idx);
		}
		finally
		{
			handler._updatingPosition = false;
		}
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
			var activeView = GetCurrentPageView() ?? _pageViews.FirstOrDefault(v => v != null);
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

		ClearRealizedItems();
		_populatedItemsSource = cv.ItemsSource;
		_populatedItemTemplate = cv.ItemTemplate;
		_isPopulated = true;

		if (cv.ItemsSource is not IEnumerable items)
		{
			SyncCurrentItem(cv, -1);
			return;
		}

		int idx = 0;
		foreach (var item in items)
		{
			var name = $"page_{idx}";
			_childNames.Add(name);
			_dataItems.Add(item);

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
						_realizedViews.Add((cv, mauiView));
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

			_pageViews.Add(realizedView);
			_stack.AddNamed(pageWidget ?? CreateFallbackPage(item), name);
			idx++;
		}

		if (_childNames.Count == 0)
		{
			SyncCurrentItem(cv, -1);
			return;
		}

		var selectedIndex = cv.CurrentItem == null ? -1 : FindNearestItemIndex(cv.CurrentItem, cv.Position);
		_currentPosition = selectedIndex >= 0 ? selectedIndex : Math.Clamp(cv.Position, 0, _childNames.Count - 1);
		if (cv.Position != _currentPosition)
		{
			_updatingPosition = true;
			try
			{
				((IElementController)cv).SetValueFromRenderer(CarouselView.PositionProperty, _currentPosition);
			}
			finally
			{
				_updatingPosition = false;
			}
		}

		ShowCurrentPageWithoutTransition();
		SyncCurrentItem(cv, _currentPosition);
	}

	int FindNearestItemIndex(object item, int position)
	{
		if (_dataItems.Count == 0)
			return -1;

		position = Math.Clamp(position, 0, _dataItems.Count - 1);

		int FindNearestMatch(Func<object?, bool> matches)
		{
			int nearest = -1;
			int nearestDistance = int.MaxValue;
			for (int i = 0; i < _dataItems.Count; i++)
			{
				int distance = Math.Abs(i - position);
				if (distance < nearestDistance && matches(_dataItems[i]))
				{
					nearest = i;
					nearestDistance = distance;
				}
			}
			return nearest;
		}

		int exact = FindNearestMatch(candidate => ReferenceEquals(candidate, item));
		return exact >= 0 ? exact : FindNearestMatch(candidate => Equals(candidate, item));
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
		if (_pageViews.Count == 0)
			return null;
		int pos = Math.Clamp(_currentPosition, 0, _pageViews.Count - 1);
		return _pageViews[pos];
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

		foreach (var (owner, view) in _realizedViews)
		{
			owner.RemoveLogicalChild(view);
			view.DisconnectHandlers();
		}
		_realizedViews.Clear();
		_pageViews.Clear();
		_childNames.Clear();
		_dataItems.Clear();
	}

	void SyncCurrentItem(CarouselView cv, int pos)
	{
		object? target = pos >= 0 && pos < _dataItems.Count ? _dataItems[pos] : null;
		if (ReferenceEquals(cv.CurrentItem, target))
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

	void ShowCurrentPage()
	{
		if (_stack == null || _childNames.Count == 0) return;
		int pos = Math.Clamp(_currentPosition, 0, _childNames.Count - 1);
		_stack.SetVisibleChildName(_childNames[pos]);
		ArrangeCurrentPageIfReady();
	}

	void ShowCurrentPageWithoutTransition()
	{
		if (_stack == null) return;
		var transitionType = _stack.GetTransitionType();
		_stack.SetTransitionType(Gtk.StackTransitionType.None);
		try
		{
			ShowCurrentPage();
		}
		finally
		{
			_stack.SetTransitionType(transitionType);
		}
	}
}
