using System.Collections;
using System.Collections.Specialized;
using System.Runtime.CompilerServices;
using CoreGraphics;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Handlers;
using AppKit;

using Microsoft.Maui.Platforms.MacOS.Platform;

namespace Microsoft.Maui.Platforms.MacOS.Handlers;

/// <summary>
/// IndicatorView handler for macOS. Renders page indicator dots.
/// </summary>
public partial class IndicatorViewHandler : MacOSViewHandler<IndicatorView, NSView>
{
	public static readonly IPropertyMapper<IndicatorView, IndicatorViewHandler> Mapper =
		new PropertyMapper<IndicatorView, IndicatorViewHandler>(ViewMapper)
		{
			[nameof(IndicatorView.Count)] = MapIndicators,
			[nameof(IndicatorView.Position)] = MapIndicators,
			[nameof(IndicatorView.IndicatorColor)] = MapIndicators,
			[nameof(IndicatorView.SelectedIndicatorColor)] = MapIndicators,
			[nameof(IndicatorView.IndicatorSize)] = MapIndicators,
			[nameof(IndicatorView.IndicatorsShape)] = MapIndicators,
			[nameof(IndicatorView.IndicatorTemplate)] = MapIndicators,
			[nameof(IndicatorView.IndicatorLayout)] = MapIndicators,
			[nameof(ITemplatedIndicatorView.IndicatorsLayoutOverride)] = MapIndicators,
			[nameof(IndicatorView.ItemsSource)] = MapItemsSource,
			[nameof(IndicatorView.MaximumVisible)] = MapIndicators,
			[nameof(IndicatorView.HideSingle)] = MapIndicators,
		};

	const string IndicatorStackLayoutTypeName = "Microsoft.Maui.Controls.IndicatorStackLayout";
	const string IndicatorStackLayoutAssemblyQualifiedName = IndicatorStackLayoutTypeName + ", Microsoft.Maui.Controls";

	// IndicatorStackLayout is internal to MAUI. These trim-safe accessors are only invoked when the
	// layout's runtime type is IndicatorStackLayout; custom IndicatorLayout instances are app-owned.
	[UnsafeAccessor(UnsafeAccessorKind.Method, Name = "Remove")]
	static extern void IndicatorStackLayoutRemove(
		[UnsafeAccessorType(IndicatorStackLayoutAssemblyQualifiedName)] object layout);

	[UnsafeAccessor(UnsafeAccessorKind.Method, Name = "ResetIndicators")]
	static extern void IndicatorStackLayoutResetIndicators(
		[UnsafeAccessorType(IndicatorStackLayoutAssemblyQualifiedName)] object layout);

	static bool IsIndicatorStackLayout(ILayout layout) =>
		layout.GetType() is { FullName: IndicatorStackLayoutTypeName } type &&
		type.Assembly == typeof(IndicatorView).Assembly;

	MacOSContainerView? _container;
	readonly List<NSView> _dots = new();
	NSView? _templatedView;
	ILayout? _templatedLayout;
	INotifyCollectionChanged? _observableItemsSource;
	IEnumerable? _lastTemplatedItemsSource;

	public IndicatorViewHandler() : base(Mapper) { }

	protected override NSView CreatePlatformView()
	{
		_container = new MacOSContainerView();
		_container.WantsLayer = true;
		return _container;
	}

	public override void SetVirtualView(IView view)
	{
		var previousVirtualView = ((IElementHandler)this).VirtualView;
		if (!ReferenceEquals(previousVirtualView, view) && previousVirtualView != null)
		{
			_templatedView?.RemoveFromSuperview();
			_templatedLayout?.DisconnectHandlers();
			_templatedView = null;
			_templatedLayout = null;
			_lastTemplatedItemsSource = null;
		}

		base.SetVirtualView(view);

		var currentVirtualView = ((IElementHandler)this).VirtualView;
		if (!ReferenceEquals(previousVirtualView, currentVirtualView))
			SubscribeItemsSource((currentVirtualView as IndicatorView)?.ItemsSource);
	}

	protected override void ConnectHandler(NSView platformView)
	{
		base.ConnectHandler(platformView);
		if (((IElementHandler)this).VirtualView is IndicatorView virtualView)
			SubscribeItemsSource(virtualView.ItemsSource);
	}

	protected override void DisconnectHandler(NSView platformView)
	{
		SubscribeItemsSource(null);
		foreach (var dot in _dots)
			dot.RemoveFromSuperview();
		_dots.Clear();
		_templatedView?.RemoveFromSuperview();
		_templatedLayout?.DisconnectHandlers();
		_templatedView = null;
		_templatedLayout = null;
		_lastTemplatedItemsSource = null;
		base.DisconnectHandler(platformView);
	}

	void SubscribeItemsSource(IEnumerable? itemsSource)
	{
		if (ReferenceEquals(_observableItemsSource, itemsSource))
			return;

		if (_observableItemsSource != null)
		{
			_observableItemsSource.CollectionChanged -= OnItemsSourceCollectionChanged;
			_observableItemsSource = null;
		}

		if (itemsSource is INotifyCollectionChanged observable)
		{
			_observableItemsSource = observable;
			_observableItemsSource.CollectionChanged += OnItemsSourceCollectionChanged;
		}
	}

	void OnItemsSourceCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
	{
		RebindTemplatedIndicators(force: true);
		UpdateIndicators();
	}

	static void NeutralizeLayout(ILayout? layout)
	{
		if (layout == null)
			return;

		if (IsIndicatorStackLayout(layout))
			IndicatorStackLayoutRemove(layout);
		layout.DisconnectHandlers();
	}

	void RebindTemplatedIndicators(bool force = false)
	{
		var layout = TemplatedLayout;
		if (layout == null || ((IElementHandler)this).VirtualView is not IndicatorView virtualView)
		{
			_lastTemplatedItemsSource = null;
			return;
		}

		var itemsSource = virtualView.ItemsSource;
		if (!force && ReferenceEquals(_lastTemplatedItemsSource, itemsSource))
			return;

		_lastTemplatedItemsSource = itemsSource;
		// IndicatorStackLayout keeps its children only in step with Count, so a same-length
		// ItemsSource replacement needs an explicit reset to rebind each indicator.
		if (IsIndicatorStackLayout(layout))
			IndicatorStackLayoutResetIndicators(layout);
	}

	ILayout? TemplatedLayout => (((IElementHandler)this).VirtualView as ITemplatedIndicatorView)?.IndicatorsLayoutOverride;

	public override void PlatformArrange(Rect rect)
	{
		base.PlatformArrange(rect);
		if (TemplatedLayout is { } layout)
			ArrangeTemplatedLayout(rect, layout);
		else
			LayoutDots(rect);
	}

	static void ArrangeTemplatedLayout(Rect rect, ILayout layout)
	{
		var size = layout.Measure(rect.Width, rect.Height);
		layout.Arrange(new Rect((rect.Width - size.Width) / 2, (rect.Height - size.Height) / 2, size.Width, size.Height));
	}

	public static void MapIndicators(IndicatorViewHandler handler, IndicatorView view)
	{
		handler.UpdateIndicators();
	}

	public static void MapItemsSource(IndicatorViewHandler handler, IndicatorView view)
	{
		handler.SubscribeItemsSource(view.ItemsSource);
		handler.RebindTemplatedIndicators();
		handler.UpdateIndicators();
	}

	void UpdateIndicators()
	{
		if (_container == null) return;

		if (((IElementHandler)this).VirtualView is not IndicatorView virtualView)
		{
			foreach (var dot in _dots)
				dot.RemoveFromSuperview();
			_dots.Clear();
			_templatedView?.RemoveFromSuperview();
			_templatedLayout?.DisconnectHandlers();
			_templatedView = null;
			_templatedLayout = null;
			_lastTemplatedItemsSource = null;
			return;
		}

		var layout = TemplatedLayout;
		if (layout == null || !ReferenceEquals(layout, _templatedLayout))
		{
			// Only remove/unsubscribe an outgoing layout that no longer belongs to IndicatorView.
			if (_templatedLayout != null && !ReferenceEquals(_templatedLayout, virtualView.IndicatorLayout))
				NeutralizeLayout(_templatedLayout);
			else
				_templatedLayout?.DisconnectHandlers();

			_templatedView?.RemoveFromSuperview();
			_templatedView = null;
			_templatedLayout = null;
			_lastTemplatedItemsSource = null;
		}

		if (layout != null)
		{
			foreach (var dot in _dots)
				dot.RemoveFromSuperview();
			_dots.Clear();

			if (_templatedView == null && MauiContext != null)
			{
				_templatedView = layout.ToMacOSPlatform(MauiContext);
				_templatedLayout = layout;
				_container.AddSubview(_templatedView);
			}

			RebindTemplatedIndicators();
			_container.InvalidateIntrinsicContentSize();
			_container.NeedsLayout = true;
			if (PlatformView.Bounds.Width > 0 && PlatformView.Bounds.Height > 0)
				ArrangeTemplatedLayout(new Rect(0, 0, PlatformView.Bounds.Width, PlatformView.Bounds.Height), layout);
			virtualView.InvalidateMeasure();
			return;
		}

		foreach (var dot in _dots)
			dot.RemoveFromSuperview();
		_dots.Clear();

		var count = virtualView.Count;
		var maxVisible = virtualView.MaximumVisible > 0 ? virtualView.MaximumVisible : int.MaxValue;
		var visibleCount = (count <= 0 || (count == 1 && virtualView.HideSingle))
			? 0
			: Math.Min(count, maxVisible);
		var position = virtualView.Position;
		var selectedIndex = visibleCount > 0 ? Math.Clamp(position, 0, visibleCount - 1) : -1;
		var size = virtualView.IndicatorSize > 0 ? virtualView.IndicatorSize : 8;
		var normalColor = virtualView.IndicatorColor ?? Colors.LightGray;
		var selectedColor = virtualView.SelectedIndicatorColor ?? Colors.DarkGray;
		var isSquare = virtualView.IndicatorsShape == IndicatorShape.Square;

		for (int i = 0; i < visibleCount; i++)
		{
			var dot = new NSView(new CGRect(0, 0, size, size));
			dot.WantsLayer = true;
			dot.Layer!.BackgroundColor = (i == selectedIndex ? selectedColor : normalColor).ToPlatformColor().CGColor;
			if (!isSquare)
				dot.Layer.CornerRadius = (nfloat)(size / 2.0);
			_dots.Add(dot);
			_container.AddSubview(dot);
		}

		if (PlatformView.Bounds.Width > 0)
			LayoutDots(new Rect(0, 0, PlatformView.Bounds.Width, PlatformView.Bounds.Height));

		_container.InvalidateIntrinsicContentSize();
		_container.NeedsLayout = true;
		virtualView.InvalidateMeasure();
	}

	void LayoutDots(Rect rect)
	{
		if (_dots.Count == 0) return;

		var virtualView = ((IElementHandler)this).VirtualView as IndicatorView;
		var size = virtualView?.IndicatorSize > 0 ? virtualView.IndicatorSize : 8;
		var spacing = size * 0.75;
		var totalWidth = _dots.Count * size + (_dots.Count - 1) * spacing;
		var startX = (rect.Width - totalWidth) / 2;
		var y = (rect.Height - size) / 2;

		for (int i = 0; i < _dots.Count; i++)
		{
			_dots[i].Frame = new CGRect(startX + i * (size + spacing), y, size, size);
		}
	}

	public override Size GetDesiredSize(double widthConstraint, double heightConstraint)
	{
		if (TemplatedLayout is { } layout)
			return layout.Measure(widthConstraint, heightConstraint);

		var virtualView = ((IElementHandler)this).VirtualView as IndicatorView;
		var size = virtualView?.IndicatorSize > 0 ? virtualView.IndicatorSize : 8;
		var count = virtualView?.Count ?? 0;
		var maxVisible = virtualView is { MaximumVisible: > 0 } ? virtualView.MaximumVisible : int.MaxValue;
		var visibleCount = (count <= 0 || (count == 1 && (virtualView?.HideSingle ?? true)))
			? 0
			: Math.Min(count, maxVisible);
		var spacing = size * 0.75;
		var width = visibleCount * size + Math.Max(0, visibleCount - 1) * spacing;
		return new Size(width, visibleCount > 0 ? size : 0);
	}
}
