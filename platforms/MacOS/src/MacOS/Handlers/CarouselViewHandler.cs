using System.Collections;
using System.Collections.Specialized;
using CoreGraphics;
using Foundation;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Handlers;
using AppKit;
using CoreFoundation;

using Microsoft.Maui.Platforms.MacOS.Platform;

namespace Microsoft.Maui.Platforms.MacOS.Handlers;

public partial class CarouselViewHandler : MacOSViewHandler<CarouselView, NSScrollView>
{
	public static readonly IPropertyMapper<CarouselView, CarouselViewHandler> Mapper =
		new PropertyMapper<CarouselView, CarouselViewHandler>(ViewMapper)
		{
			[nameof(ItemsView.ItemsSource)] = MapItemsSource,
			[nameof(ItemsView.ItemTemplate)] = MapItemTemplate,
			[nameof(CarouselView.Position)] = MapPosition,
			[nameof(CarouselView.IsSwipeEnabled)] = MapIsSwipeEnabled,
			[nameof(CarouselView.PeekAreaInsets)] = MapPeekAreaInsets,
			[nameof(CarouselView.ItemsLayout)] = MapItemsLayout,
			[nameof(CarouselView.Loop)] = MapLoop,
		};

	FlippedDocumentView? _documentView;
	NSView? _itemsContainer;
	INotifyCollectionChanged? _observableSource;
	ItemsLayout? _observedLayout;
	NSObject? _scrollObserver;
	int _itemCount;
	bool _isScrolling;
	bool _isSwipeEnabled = true;

	public CarouselViewHandler() : base(Mapper)
	{
	}

	protected override NSScrollView CreatePlatformView()
	{
		var scrollView = new NSScrollView
		{
			HasVerticalScroller = false,
			HasHorizontalScroller = false,
			AutohidesScrollers = true,
			DrawsBackground = false,
		};

		_documentView = new FlippedDocumentView();
		_itemsContainer = new NSView();
		_documentView.AddSubview(_itemsContainer);
		scrollView.DocumentView = _documentView;

		// Enable horizontal scrolling via scroll wheel/trackpad
		scrollView.HorizontalScrollElasticity = NSScrollElasticity.Allowed;
		scrollView.VerticalScrollElasticity = NSScrollElasticity.None;

		return scrollView;
	}

	protected override void ConnectHandler(NSScrollView platformView)
	{
		base.ConnectHandler(platformView);

		// Listen for scroll end to snap to nearest page
		var clipView = platformView.ContentView;
		clipView.PostsBoundsChangedNotifications = true;
		_scrollObserver = NSNotificationCenter.DefaultCenter.AddObserver(
			NSView.BoundsChangedNotification,
			OnScrollBoundsChanged,
			clipView);
	}

	protected override void DisconnectHandler(NSScrollView platformView)
	{
		if (_scrollObserver != null)
		{
			NSNotificationCenter.DefaultCenter.RemoveObserver(_scrollObserver);
			_scrollObserver = null;
		}
		UnsubscribeCollection();
		UnsubscribeLayout();
		base.DisconnectHandler(platformView);
	}

	void OnScrollBoundsChanged(Foundation.NSNotification notification)
	{
		if (_isScrolling || _itemsContainer == null || VirtualView == null || _itemCount == 0)
			return;

		// Debounce: snap after scroll settles
		_isScrolling = true;
		DispatchQueue.MainQueue.DispatchAfter(
			new DispatchTime(DispatchTime.Now, 200_000_000), // 200ms
			() =>
			{
				_isScrolling = false;
				if (VirtualView != null && PlatformView != null && _itemCount > 0)
				{
					try { SnapToNearestPage(); }
					catch { /* handler may have been disconnected */ }
				}
			});
	}

	void SnapToNearestPage()
	{
		if (_itemCount == 0 || PlatformView == null)
			return;

		var scrollX = PlatformView.ContentView.Bounds.X;
		var stride = ItemStride;
		if (stride <= 0)
			return;

		var pageIndex = (int)Math.Round(scrollX / stride);
		pageIndex = Math.Clamp(pageIndex, 0, _itemCount - 1);

		ScrollToPosition(pageIndex, true);

		if (VirtualView != null && VirtualView.Position != pageIndex)
		{
			VirtualView.Position = pageIndex;
			UpdateCurrentItem(pageIndex);
		}
	}

	void ScrollToPosition(int position, bool animated)
	{
		if (PlatformView == null || _itemCount == 0)
			return;

		var targetX = position * ItemStride;
		var scrollView = PlatformView;

		if (animated)
		{
			NSAnimationContext.RunAnimation(ctx =>
			{
				ctx.Duration = 0.3;
				ctx.AllowsImplicitAnimation = true;
				scrollView.ContentView.ScrollToPoint(new CGPoint(targetX, 0));
			}, () =>
			{
				try { scrollView.ReflectScrolledClipView(scrollView.ContentView); }
				catch { /* view may have been disconnected */ }
			});
		}
		else
		{
			PlatformView.ContentView.ScrollToPoint(new CGPoint(targetX, 0));
			PlatformView.ReflectScrolledClipView(PlatformView.ContentView);
		}
	}

	void UpdateCurrentItem(int position)
	{
		if (VirtualView?.ItemsSource == null)
			return;

		var items = VirtualView.ItemsSource;
		int index = 0;
		foreach (var item in items)
		{
			if (index == position)
			{
				VirtualView.CurrentItem = item;
				return;
			}
			index++;
		}
	}

	public override void PlatformArrange(Rect rect)
	{
		base.PlatformArrange(rect);
		LayoutItems(rect);
	}

	void LayoutItems(Rect rect)
	{
		if (_itemsContainer == null || _documentView == null)
			return;

		var subviews = _itemsContainer.Subviews;
		if (subviews.Length == 0)
			return;

		// Like iOS and Android, PeekAreaInsets narrows every item along the scroll axis. The first item rests
		// at the leading inset, so the next one shows in the trailing inset.
		var peek = PeekInsets;
		var pageWidth = Math.Max(0, rect.Width - peek.Left - peek.Right);
		var pageHeight = rect.Height;
		var spacing = ItemSpacing;
		var x = (nfloat)peek.Left;

		foreach (var subview in subviews)
		{
			subview.SetLayoutFrame(new CGRect(x, 0, pageWidth, pageHeight));
			x += (nfloat)(pageWidth + spacing);
		}

		// The last item rests at the leading inset too, so the content ends one trailing inset past it.
		var contentWidth = Math.Max(rect.Width, x - (nfloat)spacing + (nfloat)peek.Right);
		_itemsContainer.Frame = new CGRect(0, 0, contentWidth, pageHeight);
		_documentView.Frame = new CGRect(0, 0, contentWidth, pageHeight);

		// Maintain current position after layout
		if (VirtualView != null)
			ScrollToPosition(VirtualView.Position, false);
	}

	public static void MapItemsSource(CarouselViewHandler handler, CarouselView view)
	{
		handler.ReloadItems();
	}

	public static void MapItemTemplate(CarouselViewHandler handler, CarouselView view)
	{
		handler.ReloadItems();
	}

	public static void MapPosition(CarouselViewHandler handler, CarouselView view)
	{
		handler.ScrollToPosition(view.Position, true);
		handler.UpdateCurrentItem(view.Position);
	}

	public static void MapIsSwipeEnabled(CarouselViewHandler handler, CarouselView view)
	{
		handler._isSwipeEnabled = view.IsSwipeEnabled;
		if (handler.PlatformView != null)
		{
			handler.PlatformView.HorizontalScrollElasticity = view.IsSwipeEnabled
				? NSScrollElasticity.Allowed
				: NSScrollElasticity.None;
		}
	}

	public static void MapPeekAreaInsets(CarouselViewHandler handler, CarouselView view) => handler.RelayoutItems();

	public static void MapItemsLayout(CarouselViewHandler handler, CarouselView view)
	{
		handler.UnsubscribeLayout();
		if (view.ItemsLayout is ItemsLayout layout)
		{
			handler._observedLayout = layout;
			layout.PropertyChanged += handler.OnItemsLayoutPropertyChanged;
		}
		handler.RelayoutItems();
	}

	void OnItemsLayoutPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => RelayoutItems();

	void UnsubscribeLayout()
	{
		if (_observedLayout != null)
		{
			_observedLayout.PropertyChanged -= OnItemsLayoutPropertyChanged;
			_observedLayout = null;
		}
	}

	void RelayoutItems()
	{
		if (PlatformView?.Bounds.Width > 0)
			LayoutItems(new Rect(0, 0, PlatformView.Bounds.Width, PlatformView.Bounds.Height));
	}

	Thickness PeekInsets => Finite(VirtualView?.PeekAreaInsets ?? Thickness.Zero);

	double ItemSpacing => VirtualView?.ItemsLayout is LinearItemsLayout linear ? Finite(linear.ItemSpacing) : 0;

	// A NaN or infinite inset or spacing (from a binding or custom code) would poison every frame and scroll offset.
	static double Finite(double value) => double.IsFinite(value) ? value : 0;

	static Thickness Finite(Thickness insets) =>
		new(Finite(insets.Left), Finite(insets.Top), Finite(insets.Right), Finite(insets.Bottom));

	/// <summary>The distance between the leading edges of neighbouring items.</summary>
	double ItemStride
	{
		get
		{
			var peek = PeekInsets;
			return Math.Max(0, PlatformView.Bounds.Width - peek.Left - peek.Right) + ItemSpacing;
		}
	}

	public static void MapLoop(CarouselViewHandler handler, CarouselView view)
	{
		// Loop support would require duplicating items; skip for now
	}

	void UnsubscribeCollection()
	{
		if (_observableSource != null)
		{
			_observableSource.CollectionChanged -= OnCollectionChanged;
			_observableSource = null;
		}
	}

	void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
	{
		ReloadItems();
	}

	void ReloadItems()
	{
		if (_itemsContainer == null || MauiContext == null)
			return;

		UnsubscribeCollection();

		foreach (var subview in _itemsContainer.Subviews)
			subview.RemoveFromSuperview();

		var itemsSource = VirtualView?.ItemsSource;
		if (itemsSource == null)
		{
			_itemCount = 0;
			return;
		}

		if (itemsSource is INotifyCollectionChanged observable)
		{
			_observableSource = observable;
			_observableSource.CollectionChanged += OnCollectionChanged;
		}

		var template = VirtualView?.ItemTemplate;
		_itemCount = 0;

		foreach (var item in itemsSource)
		{
			var view = CreateItemView(item, template);
			if (view != null)
			{
				var platformView = view.ToMacOSPlatform(MauiContext);
				_itemsContainer.AddSubview(platformView);
				_itemCount++;
			}
		}

		if (PlatformView.Bounds.Width > 0)
			LayoutItems(new Rect(0, 0, PlatformView.Bounds.Width, PlatformView.Bounds.Height));
	}

	static IView? CreateItemView(object item, DataTemplate? template)
	{
		if (template != null)
		{
			var content = template.CreateContent();
			if (content is View view)
			{
				view.BindingContext = item;
				return view;
			}
		}

		return new Label { Text = item?.ToString() ?? string.Empty };
	}
}
