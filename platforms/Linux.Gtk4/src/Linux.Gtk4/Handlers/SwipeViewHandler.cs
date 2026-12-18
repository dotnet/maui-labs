using System.ComponentModel;
using Microsoft.Extensions.Logging;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Handlers;
using Microsoft.Maui.Layouts;
using Microsoft.Maui.Platform;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

/// <summary>
/// Lays out SwipeView content like a ContentView and slides it over the action rows.
/// </summary>
public class SwipeViewHandler : GtkViewHandler<IView, Gtk.Box>
{
	const int ActionWidth = 90;
	const double HorizontalDragSlop = 8;

	GtkLayoutPanel _canvas = null!;
	GtkLayoutPanel _contentPanel = null!;
	Gtk.Box _leftActions = null!;
	Gtk.Box _rightActions = null!;
	Gtk.GestureDrag? _gesture;
	Gtk.GestureClick? _contentClick;
	GtkAllocationObserver? _allocationObserver;
	readonly List<(SwipeItemView View, int Width, Action DetachClick)> _itemViews = new();
	readonly List<Action> _detachActionButtons = new();
	Size _arrangedSize;
	int _leftWidth;
	int _rightWidth;
	double _offset;
	double _dragStart;
	SwipeDirection? _dragDirection;
	bool _dragRejected;
	bool _dragMoved;

	public static IPropertyMapper<IView, SwipeViewHandler> Mapper =
		new PropertyMapper<IView, SwipeViewHandler>(ViewMapper)
		{
			[nameof(IContentView.Content)] = MapContent,
			[nameof(IPadding.Padding)] = MapPadding,
			[nameof(ISwipeView.LeftItems)] = MapSwipeItems,
			[nameof(ISwipeView.RightItems)] = MapSwipeItems,
			[nameof(ISwipeView.TopItems)] = MapSwipeItems,
			[nameof(ISwipeView.BottomItems)] = MapSwipeItems,
		};

	static readonly CommandMapper<IView, SwipeViewHandler> Commands = new(ViewCommandMapper)
	{
		[nameof(ISwipeView.RequestOpen)] = (handler, view, args) =>
		{
			if (view is ISwipeView swipe && args is SwipeViewOpenRequest request)
				handler.SetOpenOffset(swipe, request.OpenSwipeItem switch
				{
					OpenSwipeItem.LeftItems => GetOpenWidth(swipe, handler._leftWidth),
					OpenSwipeItem.RightItems => -GetOpenWidth(swipe, handler._rightWidth),
					_ => handler._offset,
				});
		},
		[nameof(ISwipeView.RequestClose)] = (handler, view, _) =>
		{
			if (view is ISwipeView swipe)
				handler.SetOpenOffset(swipe, 0);
		},
	};

	public SwipeViewHandler() : base(Mapper, Commands) { }

	protected override Gtk.Box CreatePlatformView()
	{
		var outer = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
		outer.SetHexpand(true);
		outer.SetOverflow(Gtk.Overflow.Hidden);

		_canvas = GtkLayoutPanel.NewWithProperties([]);
		_canvas.IsExternallyManaged = true;
		_canvas.SetHexpand(true);
		_canvas.SetVexpand(true);
		_canvas.SetOverflow(Gtk.Overflow.Hidden);

		_leftActions = Gtk.Box.New(Gtk.Orientation.Horizontal, 0);
		_rightActions = Gtk.Box.New(Gtk.Orientation.Horizontal, 0);
		_leftActions.SetVisible(false);
		_rightActions.SetVisible(false);

		_contentPanel = GtkLayoutPanel.NewWithProperties([]);
		_contentPanel.IsExternallyManaged = true;
		_canvas.AddChild(_leftActions);
		_canvas.AddChild(_rightActions);
		_canvas.AddChild(_contentPanel);
		outer.Append(_canvas);
		return outer;
	}

	protected override void ConnectHandler(Gtk.Box platformView)
	{
		base.ConnectHandler(platformView);
		_gesture = Gtk.GestureDrag.New();
		_gesture.OnDragBegin += OnDragBegin;
		_gesture.OnDragUpdate += OnDragUpdate;
		_gesture.OnDragEnd += OnDragEnd;
		platformView.AddController(_gesture);
		_contentClick = Gtk.GestureClick.New();
		_contentClick.SetButton(1);
		_contentClick.SetPropagationPhase(Gtk.PropagationPhase.Capture);
		_contentClick.OnReleased += OnContentReleased;
		_contentPanel.AddController(_contentClick);

		var logger = MauiContext?.Services.GetService(typeof(ILogger<SwipeViewHandler>)) as ILogger;
		_allocationObserver = new GtkAllocationObserver(_canvas, (width, height) =>
		{
			if (platformView.GetParent() is GtkLayoutPanel || VirtualView == null)
				return;
			var view = VirtualView;
			var generation = LayoutGeneration;
			ScrollOrientation? orientation = null;
			if (view.Parent is IScrollView scroll && platformView.GetParent() is Gtk.Viewport viewport)
			{
				width = viewport.GetAllocatedWidth();
				height = viewport.GetAllocatedHeight();
				orientation = scroll.Orientation;
			}
			bool horizontal = orientation is ScrollOrientation.Horizontal or ScrollOrientation.Both;
			bool vertical = orientation is ScrollOrientation.Vertical or ScrollOrientation.Both;
			var measured = view.Measure(horizontal ? double.PositiveInfinity : width, vertical ? double.PositiveInfinity : height);
			if (LayoutGeneration == generation && VirtualView == view)
				view.Arrange(new Rect(0, 0,
					horizontal ? Math.Max(width, measured.Width) : width,
					vertical ? Math.Max(height, measured.Height) : height));
		}, logger);
	}

	protected override void DisconnectHandler(Gtk.Box platformView)
	{
		_allocationObserver?.Dispose();
		_allocationObserver = null;
		if (_contentClick != null)
		{
			_contentClick.OnReleased -= OnContentReleased;
			_contentPanel.RemoveController(_contentClick);
			_contentClick = null;
		}
		if (_gesture != null)
		{
			_gesture.OnDragBegin -= OnDragBegin;
			_gesture.OnDragUpdate -= OnDragUpdate;
			_gesture.OnDragEnd -= OnDragEnd;
			platformView.RemoveController(_gesture);
			_gesture = null;
		}
		ClearActionViews();
		_arrangedSize = Size.Zero;
		_offset = 0;
		base.DisconnectHandler(platformView);
	}

	public override Size GetDesiredSize(double widthConstraint, double heightConstraint)
	{
		if (VirtualView is not ICrossPlatformLayout layout)
			return base.GetDesiredSize(widthConstraint, heightConstraint);

		var size = layout.CrossPlatformMeasure(widthConstraint, heightConstraint);
		return new Size(
			LayoutManager.ResolveConstraints(widthConstraint, VirtualView.Width, size.Width, VirtualView.MinimumWidth, VirtualView.MaximumWidth),
			LayoutManager.ResolveConstraints(heightConstraint, VirtualView.Height, size.Height, VirtualView.MinimumHeight, VirtualView.MaximumHeight));
	}

	public override void PlatformArrange(Rect rect)
	{
		_arrangedSize = rect.Size;
		base.PlatformArrange(rect);
		ArrangeChildren();
	}

	void ArrangeChildren()
	{
		int width = Math.Max(0, (int)Math.Ceiling(_arrangedSize.Width));
		int height = Math.Max(0, (int)Math.Ceiling(_arrangedSize.Height));
		_canvas.SetChildBounds(_contentPanel, _offset, 0, width, height);
		_canvas.SetChildBounds(_leftActions, 0, 0, _leftWidth, height);
		_canvas.SetChildBounds(_rightActions, width - _rightWidth, 0, _rightWidth, height);

		if (VirtualView is ICrossPlatformLayout layout)
			layout.CrossPlatformArrange(new Rect(0, 0, _arrangedSize.Width, _arrangedSize.Height));

		foreach (var (item, itemWidth, _) in _itemViews)
		{
			var view = (IView)item;
			view.Measure(itemWidth, height);
			view.Arrange(new Rect(0, 0, itemWidth, height));
			if (item.Handler?.PlatformView is Gtk.Widget widget)
				widget.SetSizeRequest(itemWidth, -1);
		}
	}

	void OnDragBegin(Gtk.GestureDrag sender, Gtk.GestureDrag.DragBeginSignalArgs args)
	{
		_dragStart = _offset;
		_dragDirection = null;
		_dragRejected = false;
		_dragMoved = false;
	}

	void OnDragUpdate(Gtk.GestureDrag sender, Gtk.GestureDrag.DragUpdateSignalArgs args)
	{
		if (VirtualView is not ISwipeView swipe)
			return;

		if (Math.Max(Math.Abs(args.OffsetX), Math.Abs(args.OffsetY)) > HorizontalDragSlop)
			_dragMoved = true;

		if (_dragDirection == null)
		{
			double horizontal = Math.Abs(args.OffsetX);
			double vertical = Math.Abs(args.OffsetY);
			if (_dragRejected)
				return;
			if (vertical > HorizontalDragSlop && vertical > horizontal)
			{
				_dragRejected = true;
				sender.SetState(Gtk.EventSequenceState.Denied);
				return;
			}
			if (horizontal <= HorizontalDragSlop || horizontal <= vertical)
				return;
		}

		var offset = Math.Clamp(_dragStart + args.OffsetX, -GetOpenWidth(swipe, _rightWidth), GetOpenWidth(swipe, _leftWidth));
		if (offset == _offset && (_dragDirection != null || offset == 0))
			return;

		var direction = offset > 0 ? SwipeDirection.Right : offset < 0 ? SwipeDirection.Left :
			_dragDirection ?? (_dragStart > 0 ? SwipeDirection.Right : SwipeDirection.Left);
		if (_dragDirection == null)
		{
			sender.SetState(Gtk.EventSequenceState.Claimed);
			swipe.SwipeStarted(new SwipeViewSwipeStarted(direction));
		}
		_dragDirection = direction;
		if (offset == _offset)
			return;
		MoveContent(offset);
		swipe.SwipeChanging(new SwipeViewSwipeChanging(direction, Math.Abs(offset)));
	}

	void OnDragEnd(Gtk.GestureDrag sender, Gtk.GestureDrag.DragEndSignalArgs args)
	{
		if (_dragDirection is not { } direction || VirtualView is not ISwipeView swipe)
			return;

		double extent = GetOpenWidth(swipe, _offset > 0 ? _leftWidth : _rightWidth);
		// MAUI 10 treats Threshold as the open distance; MAUI 11 uses it as the trigger.
#if NET10_0
		double threshold = extent * 0.6;
#else
		double threshold = swipe.Threshold > 0 ? Math.Min(swipe.Threshold, extent) : extent * 0.6;
#endif
		var open = extent > 0 && Math.Abs(_offset) >= threshold;
		SetOpenOffset(swipe, open ? Math.CopySign(extent, _offset) : 0);
		swipe.SwipeEnded(new SwipeViewSwipeEnded(direction, open));
		_dragDirection = null;
	}

	static double GetOpenWidth(ISwipeView swipe, int extent)
	{
#if NET10_0
		return swipe.Threshold > 0 ? Math.Min(swipe.Threshold, extent) : extent;
#else
		return extent;
#endif
	}

	void OnContentReleased(Gtk.GestureClick sender, Gtk.GestureClick.ReleasedSignalArgs args)
	{
		if (_offset != 0 && !_dragMoved && _dragDirection == null && VirtualView is ISwipeView swipe)
			SetOpenOffset(swipe, 0);
	}

	void SetOpenOffset(ISwipeView swipe, double offset)
	{
		MoveContent(offset);
		swipe.IsOpen = offset != 0;
	}

	void MoveContent(double offset)
	{
		_offset = offset;
		_leftActions.SetVisible(offset > 0);
		_rightActions.SetVisible(offset < 0);
		_canvas.MoveChild(_contentPanel, offset, 0);
	}

	public static void MapContent(SwipeViewHandler handler, IView view)
	{
		if (view is not IContentView contentView || handler.MauiContext == null)
			return;

		while (handler._contentPanel.GetFirstChild() is Gtk.Widget child)
			handler._contentPanel.RemoveChild(child);

		if (contentView.PresentedContent != null)
			handler._contentPanel.AddChild((Gtk.Widget)contentView.PresentedContent.ToPlatform(handler.MauiContext));

		MapPadding(handler, view);
	}

	static void MapPadding(SwipeViewHandler handler, IView view)
	{
		if (handler._arrangedSize is { Width: > 0, Height: > 0 } size && view is ICrossPlatformLayout layout)
		{
			layout.CrossPlatformMeasure(size.Width, size.Height);
			handler.ArrangeChildren();
		}
		GtkLayoutPanel.InvalidateLayout(handler.PlatformView);
	}

	public static void MapSwipeItems(SwipeViewHandler handler, IView view)
	{
		if (view is not ISwipeView swipe)
			return;

		handler.ClearActionViews();
		handler.SetOpenOffset(swipe, 0);
		handler._leftWidth = handler.BuildSideActions(handler._leftActions, swipe.LeftItems, swipe);
		handler._rightWidth = handler.BuildSideActions(handler._rightActions, swipe.RightItems, swipe);
		if (handler._arrangedSize is { Width: > 0, Height: > 0 })
			handler.ArrangeChildren();
	}

	void ClearActionViews()
	{
		foreach (var detach in _detachActionButtons)
			detach();
		_detachActionButtons.Clear();
		foreach (var row in new[] { _leftActions, _rightActions })
			while (row.GetFirstChild() is Gtk.Widget child)
				row.Remove(child);

		foreach (var (item, _, detachClick) in _itemViews)
		{
			detachClick();
			item.DisconnectHandlers();
		}
		_itemViews.Clear();
	}

	int BuildSideActions(Gtk.Box row, ISwipeItems? items, ISwipeView swipe)
	{
		if (items == null)
			return 0;

		int width = 0;
		foreach (var item in items)
		{
			switch (item)
			{
				case SwipeItem { IsVisible: true } button:
					row.Append(CreateActionButton(button, items, swipe));
					width += ActionWidth;
					break;
				case SwipeItemView { IsVisible: true } itemView when MauiContext != null:
					var widget = (Gtk.Widget)itemView.ToPlatform(MauiContext);
					GtkLayoutPanel.MarkExternallyManaged(widget);
					var measured = ((IView)itemView).Measure(double.PositiveInfinity, double.PositiveInfinity);
					var itemWidth = (int)Math.Ceiling(measured.Width > 0 ? measured.Width : ActionWidth);
					widget.SetSizeRequest(itemWidth, -1);
					widget.SetVexpand(true);
					row.Append(widget);
					_itemViews.Add((itemView, itemWidth, ConnectActionClick(widget, itemView, items, swipe)));
					width += itemWidth;
					break;
			}
		}
		return width;
	}

	Action ConnectActionClick(Gtk.Widget widget, SwipeItemView item, ISwipeItems items, ISwipeView swipe)
	{
		var click = Gtk.GestureClick.New();
		var attached = true;
		click.SetButton(1);
		click.SetPropagationPhase(Gtk.PropagationPhase.Capture);
		click.OnReleased += OnReleased;
		widget.AddController(click);
		return () =>
		{
			attached = false;
			click.OnReleased -= OnReleased;
			widget.RemoveController(click);
		};

		void OnReleased(Gtk.GestureClick sender, Gtk.GestureClick.ReleasedSignalArgs args)
		{
			if (!item.IsEnabled)
				return;

			GLib.Functions.IdleAdd(GLib.Constants.PRIORITY_DEFAULT_IDLE, () =>
			{
				if (attached && ReferenceEquals(VirtualView, swipe) && item.IsEnabled)
				{
					((ISwipeItem)item).OnInvoked();
					if (attached && ReferenceEquals(VirtualView, swipe) && items.SwipeBehaviorOnInvoked != SwipeBehaviorOnInvoked.RemainOpen)
						SetOpenOffset(swipe, 0);
				}
				return false;
			});
		}
	}

	Gtk.Button CreateActionButton(SwipeItem button, ISwipeItems items, ISwipeView swipe)
	{
		var widget = Gtk.Button.New();
		widget.SetChild(Gtk.Label.New(button.Text ?? string.Empty));
		widget.SetSizeRequest(ActionWidth, -1);
		widget.SetVexpand(true);
		widget.SetSensitive(button.IsEnabled);
		PropertyChangedEventHandler propertyChanged = (_, args) =>
		{
			if (string.IsNullOrEmpty(args.PropertyName) || args.PropertyName == nameof(SwipeItem.IsEnabled))
				widget.SetSensitive(button.IsEnabled);
		};
		button.PropertyChanged += propertyChanged;
		_detachActionButtons.Add(() => button.PropertyChanged -= propertyChanged);

		var cssProvider = Gtk.CssProvider.New();
		var background = ToGtkColor(button.BackgroundColor ?? Colors.LightGray);
		cssProvider.LoadFromString(
			$"button {{ background-image: none; background-color: {background}; color: white; border-radius: 0; border: none; }}");
		widget.GetStyleContext().AddProvider(cssProvider, Gtk.Constants.STYLE_PROVIDER_PRIORITY_APPLICATION);
		widget.OnClicked += (_, _) =>
		{
			((ISwipeItem)button).OnInvoked();
			if (items.SwipeBehaviorOnInvoked != SwipeBehaviorOnInvoked.RemainOpen)
				SetOpenOffset(swipe, 0);
		};
		return widget;
	}
}
