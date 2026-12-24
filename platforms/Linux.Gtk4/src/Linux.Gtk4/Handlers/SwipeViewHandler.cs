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
	readonly ActionSide _leftSide = new();
	readonly ActionSide _rightSide = new();
	Size _arrangedSize;
	int _leftWidth;
	int _rightWidth;
	double _offset;
	double _dragStart;
	SwipeDirection? _dragDirection;
	bool _dragRejected;
	bool _dragMoved;
	uint _executeSource;
	int _openChanges;
	readonly Queue<(ISwipeView Swipe, ISwipeItem? Item, SwipeDirection Direction, double Offset)> _pendingExecutes = new();

	public static IPropertyMapper<IView, SwipeViewHandler> Mapper =
		new PropertyMapper<IView, SwipeViewHandler>(ViewMapper)
		{
			[nameof(IContentView.Content)] = MapContent,
			[nameof(IPadding.Padding)] = MapPadding,
			[nameof(ISwipeView.LeftItems)] = (handler, view) => handler.RebuildSide(view, true),
			[nameof(ISwipeView.RightItems)] = (handler, view) => handler.RebuildSide(view, false),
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
		_gesture.SetPropagationPhase(Gtk.PropagationPhase.Capture);
		platformView.AddController(_gesture);
		_contentClick = Gtk.GestureClick.New();
		_contentClick.SetButton(1);
		_contentClick.SetPropagationPhase(Gtk.PropagationPhase.Capture);
		_contentClick.OnPressed += OnContentPressed;
		_contentClick.OnReleased += OnContentReleased;
		platformView.AddController(_contentClick);
		_gesture.Group(_contentClick);

		var logger = MauiContext?.Services.GetService(typeof(ILogger<SwipeViewHandler>)) as ILogger;
		_allocationObserver = new GtkAllocationObserver(_canvas, (width, height) =>
		{
			if (VirtualView is not { } view)
				return;
			var generation = LayoutGeneration;
			ScrollOrientation? orientation = null;
			if (view.Parent is IScrollView scroll && platformView.GetParent() is Gtk.Viewport viewport)
			{
				width = viewport.GetAllocatedWidth();
				height = viewport.GetAllocatedHeight();
				orientation = scroll.Orientation;
			}
			else if (platformView.GetParent() is not Gtk.Window)
				return;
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
		if (_executeSource != 0)
			GLib.Functions.SourceRemove(_executeSource);
		_executeSource = 0;
		_pendingExecutes.Clear();
		_allocationObserver?.Dispose();
		_allocationObserver = null;
		if (_contentClick != null)
		{
			_contentClick.OnPressed -= OnContentPressed;
			_contentClick.OnReleased -= OnContentReleased;
			platformView.RemoveController(_contentClick);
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
		if (VirtualView is ISwipeView swipe)
			SetOpenOffset(swipe, 0);
		ClearSide(_leftActions, _leftSide);
		ClearSide(_rightActions, _rightSide);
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

		foreach (var (item, itemWidth) in _leftSide.Views.Concat(_rightSide.Views))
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
		var offset = open ? Math.CopySign(extent, _offset) : 0;
		var items = _offset > 0 ? swipe.LeftItems : swipe.RightItems;
		_dragDirection = null;
		var startedOnThisSide = _dragStart != 0 && Math.Sign(_dragStart) == Math.Sign(_offset);
		if (open && items?.Mode == SwipeMode.Execute && !startedOnThisSide)
		{
			// Commands may synchronously remove the row. Retiring a gesture controller
			// inside GTK's drag-end emission can crash GTK, so invoke after it returns.
			// Each gesture runs its own action, in order, even if two end before GTK goes idle.
			// The action is the one shown when the gesture qualifies, whatever runs before the callback does.
			var item = items.FirstOrDefault(item => item is SwipeItem { IsVisible: true } or SwipeItemView { IsVisible: true });
			_pendingExecutes.Enqueue((swipe, item, direction, offset));
			if (_executeSource == 0)
				_executeSource = GLib.Functions.IdleAdd(GLib.Constants.PRIORITY_DEFAULT_IDLE, RunPendingExecutes);
			return;
		}
		SetOpenOffset(swipe, offset);
		swipe.SwipeEnded(new SwipeViewSwipeEnded(direction, offset != 0));
	}

	bool RunPendingExecutes()
	{
		_executeSource = 0;
		while (_pendingExecutes.TryDequeue(out var pending))
		{
			if (ReferenceEquals(((IElementHandler)this).VirtualView, pending.Swipe))
				ExecuteSwipe(pending.Swipe, pending.Item, pending.Direction, pending.Offset);
		}
		return false;
	}

	void ExecuteSwipe(ISwipeView swipe, ISwipeItem? item, SwipeDirection direction, double offset)
	{
		// A swipe executes the one action it qualified on, if the side still has that instance, shown and enabled: never
		// another, even one that compares equal to it.
		// The side's items are read again, as the view hands out a snapshot of them.
		var items = offset > 0 ? swipe.LeftItems : swipe.RightItems;
		bool enabled = item != null && items.Any(candidate => ReferenceEquals(candidate, item)) && item is SwipeItem { IsVisible: true, IsEnabled: true } or SwipeItemView { IsVisible: true, IsEnabled: true };
		var openChanges = _openChanges;
		if (enabled)
			item!.OnInvoked();

		if (ReferenceEquals(((IElementHandler)this).VirtualView, swipe))
		{
			if (items.SwipeBehaviorOnInvoked != SwipeBehaviorOnInvoked.RemainOpen)
				SetOpenOffset(swipe, 0);
			// RemainOpen keeps whatever the command did: closing the swipe or opening the other side wins.
			else if (_openChanges == openChanges)
				SetOpenOffset(swipe, Math.CopySign(GetOpenWidth(swipe, offset > 0 ? _leftWidth : _rightWidth), offset));
			swipe.SwipeEnded(new SwipeViewSwipeEnded(direction, _offset != 0));
		}
	}

	static double GetOpenWidth(ISwipeView swipe, int extent)
	{
#if NET10_0
		return swipe.Threshold > 0 ? Math.Min(swipe.Threshold, extent) : extent;
#else
		return extent;
#endif
	}

	void OnContentPressed(Gtk.GestureClick sender, Gtk.GestureClick.PressedSignalArgs args)
	{
		if (_offset != 0 && args.X >= Math.Max(0, _offset) &&
			args.X < Math.Min(_arrangedSize.Width, _arrangedSize.Width + _offset))
			sender.SetState(Gtk.EventSequenceState.Claimed);
	}

	void OnContentReleased(Gtk.GestureClick sender, Gtk.GestureClick.ReleasedSignalArgs args)
	{
		if (_offset != 0 && !_dragMoved && _dragDirection == null &&
			args.X >= Math.Max(0, _offset) && args.X < Math.Min(_arrangedSize.Width, _arrangedSize.Width + _offset) &&
			VirtualView is ISwipeView swipe)
			SetOpenOffset(swipe, 0);
	}

	void SetOpenOffset(ISwipeView swipe, double offset)
	{
		_openChanges++;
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
		handler.RebuildSide(view, true);
		handler.RebuildSide(view, false);
	}

	sealed class ActionSide
	{
		public readonly List<Action> Detach = new();
		public readonly List<(SwipeItemView View, int Width)> Views = new();
	}

	void RebuildSide(IView view, bool left)
	{
		if (view is not ISwipeView swipe)
			return;
		var row = left ? _leftActions : _rightActions;
		var side = left ? _leftSide : _rightSide;
		bool wasOpen = left ? _offset > 0 : _offset < 0;
		ClearSide(row, side);
		int width = BuildSideActions(row, side, left ? swipe.LeftItems : swipe.RightItems, swipe, left);
		if (left)
			_leftWidth = width;
		else
			_rightWidth = width;
		if (wasOpen)
			SetOpenOffset(swipe, (left ? 1 : -1) * GetOpenWidth(swipe, width));
		if (_arrangedSize is { Width: > 0, Height: > 0 })
			ArrangeChildren();
	}

	static void ClearSide(Gtk.Box row, ActionSide side)
	{
		foreach (var detach in side.Detach)
			detach();
		side.Detach.Clear();
		while (row.GetFirstChild() is Gtk.Widget child)
			row.Remove(child);
		foreach (var (item, _) in side.Views)
		{
			item.DisconnectHandlers();
		}
		side.Views.Clear();
	}

	int BuildSideActions(Gtk.Box row, ActionSide side, ISwipeItems? items, ISwipeView swipe, bool left)
	{
		if (items == null)
			return 0;

		int width = 0;
		foreach (var item in items)
		{
			if (item is Element element)
			{
				PropertyChangedEventHandler changed = (_, args) =>
				{
					if (args.PropertyName is nameof(SwipeItem.IsVisible) or nameof(SwipeItem.Text) or nameof(SwipeItem.BackgroundColor) or nameof(SwipeItem.IconImageSource))
						RebuildSide((IView)swipe, left);
				};
				element.PropertyChanged += changed;
				side.Detach.Add(() => element.PropertyChanged -= changed);
			}
			switch (item)
			{
				case SwipeItem { IsVisible: true } button:
					row.Append(CreateActionButton(button, items, swipe, side));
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
					side.Views.Add((itemView, itemWidth));
					side.Detach.Add(ConnectActionClick(widget, itemView, items, swipe));
					EventHandler invalidated = (_, _) =>
					{
						GLib.Functions.IdleAdd(0, () =>
						{
							if (ReferenceEquals(((IElementHandler)this).VirtualView, swipe) &&
								side.Views.Any(x => ReferenceEquals(x.View, itemView)))
								RebuildSide((IView)swipe, left);
							return false;
						});
					};
					itemView.MeasureInvalidated += invalidated;
					side.Detach.Add(() => itemView.MeasureInvalidated -= invalidated);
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
					if (ReferenceEquals(((IElementHandler)this).VirtualView, swipe) && items.SwipeBehaviorOnInvoked != SwipeBehaviorOnInvoked.RemainOpen)
						SetOpenOffset(swipe, 0);
				}
				return false;
			});
		}
	}

	Gtk.Button CreateActionButton(SwipeItem button, ISwipeItems items, ISwipeView swipe, ActionSide side)
	{
		var widget = Gtk.Button.New();
		if (button.IconImageSource is { } source)
		{
			var content = Gtk.Box.New(Gtk.Orientation.Vertical, 2);
			content.SetHalign(Gtk.Align.Center);
			content.SetValign(Gtk.Align.Center);
			var picture = Gtk.Picture.New();
			picture.SetSizeRequest(24, 24);
			picture.SetCanShrink(true);
			picture.SetContentFit(Gtk.ContentFit.Contain);
			content.Append(picture);
			content.Append(Gtk.Label.New(button.Text ?? string.Empty));
			widget.SetChild(content);
			var cancellation = new CancellationTokenSource();
			side.Detach.Add(() => { cancellation.Cancel(); cancellation.Dispose(); });
			_ = LoadActionIcon(source, picture, cancellation.Token);
		}
		else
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
		side.Detach.Add(() => button.PropertyChanged -= propertyChanged);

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

	async Task LoadActionIcon(IImageSource source, Gtk.Picture picture, CancellationToken token)
	{
		try
		{
			var fontManager = MauiContext?.Services.GetService(typeof(IGtkFontManager)) as IGtkFontManager;
			var texture = await GtkImageSourceLoader.LoadTextureAsync(source, token, fontManager);
			if (!token.IsCancellationRequested)
				GLib.Functions.IdleAdd(0, () =>
				{
					if (!token.IsCancellationRequested)
						picture.SetPaintable(texture);
					return false;
				});
		}
		catch (OperationCanceledException) { }
		catch (Exception ex)
		{
			var logger = MauiContext?.Services.GetService(typeof(ILogger<SwipeViewHandler>)) as ILogger;
			logger?.LogWarning(ex, "Unable to load SwipeItem icon");
		}
	}
}
