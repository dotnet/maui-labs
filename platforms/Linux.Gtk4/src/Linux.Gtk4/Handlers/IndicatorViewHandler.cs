using System.Collections;
using System.Collections.Specialized;
using System.Runtime.CompilerServices;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Handlers;
using Microsoft.Maui.Platform;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

/// <summary>
/// Handler for IndicatorView. Renders position indicators as a row of dot widgets
/// that highlight the current position (commonly used with CarouselView).
/// </summary>
public class IndicatorViewHandler : GtkViewHandler<IView, Gtk.Box>
{
	const string IndicatorStackLayoutTypeName = "Microsoft.Maui.Controls.IndicatorStackLayout";

	[UnsafeAccessor(UnsafeAccessorKind.Method, Name = "ResetIndicators")]
	static extern void ResetIndicators(
		[UnsafeAccessorType(IndicatorStackLayoutTypeName + ", Microsoft.Maui.Controls")] object layout);

	static bool IsIndicatorStackLayout(ILayout layout) =>
		layout.GetType() is { FullName: IndicatorStackLayoutTypeName } type &&
		type.Assembly == typeof(IndicatorView).Assembly;

	readonly List<Gtk.DrawingArea> _dots = new();
	readonly Platform.GtkUiThread _uiThread = new();
	Gtk.Widget? _templatedWidget;
	ILayout? _templatedLayout;
	IEnumerable? _lastItemsSource;
	INotifyCollectionChanged? _observableItemsSource;

	public static IPropertyMapper<IView, IndicatorViewHandler> Mapper =
		new PropertyMapper<IView, IndicatorViewHandler>(ViewMapper)
		{
			["Count"] = MapIndicators,
			["Position"] = MapPosition,
			["IndicatorColor"] = MapIndicatorColor,
			["SelectedIndicatorColor"] = MapIndicatorColor,
			["IndicatorSize"] = MapIndicators,
			["IndicatorsShape"] = MapIndicators,
			["MaximumVisible"] = MapIndicators,
			["HideSingle"] = MapIndicators,
			[nameof(IndicatorView.IndicatorTemplate)] = MapIndicators,
			[nameof(IndicatorView.IndicatorLayout)] = MapIndicators,
			[nameof(ITemplatedIndicatorView.IndicatorsLayoutOverride)] = MapIndicators,
			[nameof(IndicatorView.ItemsSource)] = MapItemsSource,
		};

	public IndicatorViewHandler() : base(Mapper) { }

	protected override Gtk.Box CreatePlatformView()
	{
		var box = Gtk.Box.New(Gtk.Orientation.Horizontal, 4);
		box.SetHalign(Gtk.Align.Center);
		box.SetValign(Gtk.Align.Center);
		return box;
	}

	protected override void ConnectHandler(Gtk.Box platformView)
	{
		base.ConnectHandler(platformView);
		if (VirtualView is IndicatorView iv)
		{
			SubscribeItemsSource(iv.ItemsSource);
			UpdateIndicators(iv);
		}
	}

	protected override void DisconnectHandler(Gtk.Box platformView)
	{
		SubscribeItemsSource(null);
		ClearDots();
		ClearTemplatedLayout();
		base.DisconnectHandler(platformView);
	}

	public static void MapIndicators(IndicatorViewHandler handler, IView view)
	{
		handler.RunOnUiThread(() => handler.UpdateIndicators(handler.VirtualView as IndicatorView));
	}

	public static void MapPosition(IndicatorViewHandler handler, IView view)
	{
		handler.RunOnUiThread(() =>
		{
			if (handler._templatedLayout == null)
				handler.UpdateSelection(handler.VirtualView as IndicatorView);
		});
	}

	public static void MapIndicatorColor(IndicatorViewHandler handler, IView view)
	{
		MapPosition(handler, view);
	}

	static void MapItemsSource(IndicatorViewHandler handler, IView view)
	{
		handler.RunOnUiThread(() =>
		{
			if (handler.VirtualView is IndicatorView iv)
			{
				handler.SubscribeItemsSource(iv.ItemsSource);
				handler.RebindTemplatedIndicators();
				handler.UpdateIndicators(iv);
			}
		});
	}

	void SubscribeItemsSource(IEnumerable? itemsSource)
	{
		if (ReferenceEquals(_observableItemsSource, itemsSource))
			return;

		if (_observableItemsSource != null)
			_observableItemsSource.CollectionChanged -= OnItemsSourceCollectionChanged;

		_observableItemsSource = itemsSource as INotifyCollectionChanged;
		if (_observableItemsSource != null)
			_observableItemsSource.CollectionChanged += OnItemsSourceCollectionChanged;
	}

	void OnItemsSourceCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
	{
		RunOnUiThread(() =>
		{
			RebindTemplatedIndicators(force: true);
			UpdateIndicators(VirtualView as IndicatorView);
		});
	}

	ILayout? TemplatedLayout => (VirtualView as ITemplatedIndicatorView)?.IndicatorsLayoutOverride;

	void RebindTemplatedIndicators(bool force = false)
	{
		var layout = TemplatedLayout;
		if (layout == null || !IsIndicatorStackLayout(layout) || VirtualView is not IndicatorView iv)
			return;

		if (!force && ReferenceEquals(_lastItemsSource, iv.ItemsSource))
			return;

		_lastItemsSource = iv.ItemsSource;
		// The exact-type accessor keeps MAUI's internal reset reachable under trimming.
		// App-owned layouts are hosted, but their children and binding remain untouched.
		ResetIndicators(layout);
	}

	void ClearDots()
	{
		foreach (var dot in _dots)
			if (dot.GetParent() is Gtk.Box parent)
				parent.Remove(dot);
		_dots.Clear();
	}

	void ClearTemplatedLayout()
	{
		if (_templatedWidget?.GetParent() is Gtk.Box parent)
			parent.Remove(_templatedWidget);
		if (_templatedLayout is VisualElement oldLayout)
			oldLayout.DisconnectHandlers();
		_templatedWidget = null;
		_templatedLayout = null;
		_lastItemsSource = null;
	}

	void UpdateIndicators(IndicatorView? iv)
	{
		var layout = TemplatedLayout;
		if (layout != null && iv != null && MauiContext != null)
		{
			ClearDots();
			if (!ReferenceEquals(layout, _templatedLayout))
			{
				ClearTemplatedLayout();
				_templatedWidget = (Gtk.Widget)layout.ToPlatform(MauiContext);
				_templatedLayout = layout;
				PlatformView.Append(_templatedWidget);
			}
			RebindTemplatedIndicators();
			iv.InvalidateMeasure();
			return;
		}

		ClearTemplatedLayout();
		RebuildDots(iv);
	}

	public override Size GetDesiredSize(double widthConstraint, double heightConstraint)
	{
		if (TemplatedLayout is { } layout)
			return layout.Measure(widthConstraint, heightConstraint);
		return base.GetDesiredSize(widthConstraint, heightConstraint);
	}

	public override void PlatformArrange(Rect rect)
	{
		base.PlatformArrange(rect);
		if (TemplatedLayout is { } layout)
		{
			var size = layout.Measure(rect.Width, rect.Height);
			layout.Arrange(new Rect((rect.Width - size.Width) / 2, (rect.Height - size.Height) / 2,
				size.Width, size.Height));
		}
	}

	// Count and Position follow the carousel's collection, which can change on any thread.
	void RunOnUiThread(Action action)
	{
		if (_uiThread.IsCurrent)
			action();
		else
			_uiThread.Post(() =>
			{
				if (VirtualView != null)
					action();
			});
	}

	void RebuildDots(IndicatorView? iv)
	{
		ClearDots();

		if (iv == null) return;

		int count = iv.Count;
		if (iv.MaximumVisible > 0 && iv.MaximumVisible < count)
			count = iv.MaximumVisible;
		if (count <= 1 && iv.HideSingle)
			return;

		double size = iv.IndicatorSize > 0 ? iv.IndicatorSize : 8;

		for (int i = 0; i < count; i++)
		{
			int idx = i;
			var dot = Gtk.DrawingArea.New();
			dot.SetContentWidth((int)size);
			dot.SetContentHeight((int)size);
			dot.SetDrawFunc((area, cr, w, h) =>
			{
				DrawDot(cr, w, h, iv, idx);
			});

			// Allow clicking to change position
			var gesture = Gtk.GestureClick.New();
			int capturedIdx = i;
			gesture.OnReleased += (s, e) =>
			{
				if (iv != null) ((IIndicatorView)iv).Position = capturedIdx;
			};
			dot.AddController(gesture);

			_dots.Add(dot);
			PlatformView.Append(dot);
		}
	}

	void DrawDot(Cairo.Context cr, int w, int h, IndicatorView iv, int index)
	{
		bool selected = index == iv.Position;
		Color color = selected
			? (iv.SelectedIndicatorColor ?? Colors.DodgerBlue)
			: (iv.IndicatorColor ?? Colors.LightGray);

		cr.SetSourceRgba(color.Red, color.Green, color.Blue, color.Alpha);

		if (iv.IndicatorsShape == IndicatorShape.Square)
		{
			cr.Rectangle(1, 1, w - 2, h - 2);
		}
		else
		{
			double cx = w / 2.0, cy = h / 2.0, r = Math.Min(cx, cy) - 1;
			cr.Arc(cx, cy, r, 0, 2 * Math.PI);
		}

		cr.Fill();
	}

	void UpdateSelection(IndicatorView? iv)
	{
		if (iv == null) return;
		foreach (var dot in _dots)
			dot.QueueDraw();
	}
}
