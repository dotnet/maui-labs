using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Handlers;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Platform;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

/// <summary>
/// CollectionView handler using Gtk.ListView/Gtk.GridView and GTK selection models.
/// Supports ItemsSource, selection mode/selection state, EmptyView, Header/Footer,
/// scrollbar visibility, ItemTemplate, and linear/grid ItemsLayout orientation and span.
/// </summary>
public class CollectionViewHandler : GtkViewHandler<IView, Gtk.ScrolledWindow>
{
	const int MaximumScrollAttempts = 8;
	static Gtk.CssProvider? _surfaceCssProvider;
	Gtk.ListView? _listView;
	Gtk.GridView? _gridView;
	INotifyPropertyChanged? _observedLayout;
	Gtk.Widget? ItemsWidget => (Gtk.Widget?)_gridView ?? _listView;
	Gtk.SignalListItemFactory? _factory;
	Gtk.StringList? _model;
	Gtk.SelectionModel? _selectionModel;
	bool _usesTemplateFactory;
	(object?, object?, object?, object?, object?, object?) _specialRowState;
	readonly List<object?> _items = [];
	// The enumerated ItemsSource, so a Header, Footer or EmptyView change can rebuild the rows
	// without enumerating the source again.
	readonly List<(object? Item, bool IsGroupHeader, string Text)> _dataRows = [];
	// Header, footer and EmptyView are rows of the items view itself: it has to stay the
	// ScrolledWindow's direct child to keep virtualization, so they can't be widgets around it.
	int _headerRowCount;
	// The views shown in the Header, Footer and EmptyView rows, whether the app passed them in or
	// they come from a template. They stay logical children of the CollectionView while set, keep
	// their state while rows recycle, and move to whichever list item shows the row.
	readonly Dictionary<SpecialRow, SpecialRowView> _specialViews = [];
	// Includes native string labels, whose themed parent row contributes to
	// the scrolling extent just as it does for MAUI header/footer views.
	readonly Dictionary<SpecialRow, Gtk.ListItem> _boundSpecialRows = [];
	GtkAllocationObserver? _viewportObserver;
	Gtk.Adjustment? _horizontalAdjustment;
	Gtk.Adjustment? _verticalAdjustment;
	Gtk.Box? _emptyRowBox;
	readonly HashSet<int> _groupHeaderIndices = [];
	readonly Dictionary<nint, (Gtk.ListItem Item, CollectionView Owner, View View)> _realizedViews = [];
	bool _updatingSelection;
	INotifyCollectionChanged? _observedCollection;
	readonly Dictionary<Gtk.Widget, GtkAllocationObserver> _templateAllocations = [];
	readonly List<string> _rowTexts = [];
	readonly Dictionary<nint, Gtk.ListItem> _boundItems = [];
	readonly HashSet<INotifyCollectionChanged> _observedGroups = new(ReferenceEqualityComparer.Instance);
	readonly Queue<(object? Sender, NotifyCollectionChangedEventArgs Change, int Epoch)> _collectionChanges = [];
	readonly GtkUiThread _uiThread = new();
	object? _mappedSource;
	bool _hasMappedSource;
	bool _applyingCollectionChange;
	NotifyCollectionChangedEventArgs? _collectionChange;
	object? _collectionSender;
	int _collectionEpoch;
	ScrollUpdate? _scrollUpdate;
	bool _modelResetPending;
	uint _scrollUpdateSource;
	int _scrollUpdateAttempts;
	int _scrollUpdateUnsizedIndex = -1;
	int _scrollRequestUnsizedIndex = -1;
	double _scrollUpdateUpper = double.NaN;
	ScrollRequest? _pendingScrollTo;

	readonly record struct Row(object? Item, bool IsGroupHeader, string Text);
	readonly record struct ScrollUpdate(ItemsUpdatingScrollMode Mode, double Offset,
		object? Item, int Index, double ItemOffset);
	sealed record ScrollRequest(object? Item, int Index, ScrollToPosition Position, bool KeepStart, int IssuedIndex)
	{
		public double LastUpper { get; set; } = double.NaN;
		public int Attempts { get; set; }
	}
	bool _remainingItemsThresholdReached;
	bool _remainingItemsScrollPending;
	bool _remainingItemsSourceChanged;
	double _remainingItemsSourceHorizontalOffset;
	double _remainingItemsSourceVerticalOffset;
	uint _remainingItemsCheckSource;

	public static IPropertyMapper<IView, CollectionViewHandler> Mapper =
		new PropertyMapper<IView, CollectionViewHandler>(ViewMapper)
		{
			["ItemsSource"] = MapItemsSource,
			[nameof(ItemsView.RemainingItemsThreshold)] = (handler, _) =>
			{
				handler._remainingItemsThresholdReached = false;
				handler._remainingItemsScrollPending = false;
				handler._viewportObserver?.Invalidate();
			},
			["SelectionMode"] = MapSelectionMode,
			["SelectedItem"] = MapSelectedItem,
			["SelectedItems"] = MapSelectedItems,
			["EmptyView"] = MapEmptyView,
			["EmptyViewTemplate"] = MapEmptyView,
			["Header"] = MapHeader,
			["HeaderTemplate"] = MapHeader,
			["Footer"] = MapFooter,
			["FooterTemplate"] = MapFooter,
			["ItemsLayout"] = MapItemsLayout,
			["ItemTemplate"] = MapItemTemplate,
			["GroupHeaderTemplate"] = MapItemTemplate,
			["ItemSizingStrategy"] = MapItemSizingStrategy,
			["ItemsUpdatingScrollMode"] = MapItemsUpdatingScrollMode,
			["IsGrouped"] = MapIsGrouped,
			["CanReorderItems"] = MapCanReorderItems,
			["HorizontalScrollBarVisibility"] = MapScrollBarVisibility,
			["VerticalScrollBarVisibility"] = MapScrollBarVisibility,
			[nameof(IView.Background)] = MapBackgroundColor,
			["BackgroundColor"] = MapBackgroundColor,
			["IsInAccessibleTree"] = MapAccessibility,
			["Description"] = MapAccessibility,
			["HeadingLevel"] = MapAccessibility,
			["Hint"] = MapAccessibility,
			["ExcludedWithChildren"] = MapAccessibility,
			[nameof(IView.Semantics)] = (handler, view) =>
			{
				MapSemantics(handler, view);
				MapAccessibility(handler, view);
			},
		};

	public CollectionViewHandler() : base(Mapper) { }

	protected override Gtk.ScrolledWindow CreatePlatformView()
	{
		var scrolled = Gtk.ScrolledWindow.New();
		scrolled.SetVexpand(true);
		scrolled.SetHexpand(true);
		scrolled.SetPolicy(Gtk.PolicyType.Automatic, Gtk.PolicyType.Automatic);
		// Prevent GTK from expanding ScrolledWindow to full content height —
		// MAUI drives sizing through PlatformArrange / SetSizeRequest.
		scrolled.SetPropagateNaturalHeight(false);

		_model = Gtk.StringList.New(null);

		RebuildListView();

		// The scrollable items view is the direct child for proper virtualization.
		scrolled.SetChild(ItemsWidget!);

		return scrolled;
	}

	void RebuildListView()
	{
		var hadView = ItemsWidget != null;
		if (hadView)
		{
			SetItemsModel(null);
			_listView?.SetFactory(null);
			_gridView?.SetFactory(null);
			ClearRealizedViews();
		}
		DisconnectFactory();
		_boundItems.Clear();
		ClearTemplateAllocations();

		var collectionView = VirtualView as CollectionView;
		_usesTemplateFactory = NeedsTemplateFactory(collectionView);
		_factory = _usesTemplateFactory ? BuildTemplateFactory() : BuildStringFactory();

		if (_selectionModel == null)
			_selectionModel = Gtk.NoSelection.New(_model);

		_listView = null;
		_gridView = null;
		if (collectionView?.ItemsLayout is GridItemsLayout grid)
		{
			_gridView = Gtk.GridView.New(_selectionModel, _factory);
			ConfigureGrid(grid);
		}
		else
		{
			_listView = Gtk.ListView.New(_selectionModel, _factory);
			_listView.SetOrientation(IsHorizontal ? Gtk.Orientation.Horizontal : Gtk.Orientation.Vertical);
			if (collectionView?.ItemTemplate == null && collectionView?.GroupHeaderTemplate == null)
				_listView.AddCssClass("navigation-sidebar");
		}
		EnsureSurfaceCss();
		ItemsWidget!.AddCssClass("maui-collectionview-surface");
		ItemsWidget!.SetVexpand(true);
		ItemsWidget.SetHexpand(true);

		// Replace in the ScrolledWindow directly
		if (hadView)
			PlatformView?.SetChild(ItemsWidget);
		IssueScrollRequest();
	}

	void SetItemsModel(Gtk.SelectionModel? model)
	{
		var previousItems = _boundItems.Values.ToArray();
		_boundItems.Clear();
		_listView?.SetModel(model);
		_gridView?.SetModel(model);
		GC.KeepAlive(previousItems);
		if (model != null)
			IssueScrollRequest();
	}

	void ConfigureGrid(GridItemsLayout layout)
	{
		if (_gridView == null)
			return;
		var span = (uint)(_dataRows.Count == 0 ? 1 : Math.Max(layout.Span, 1));
		_gridView.SetMinColumns(1);
		_gridView.SetMaxColumns(span);
		_gridView.SetMinColumns(span);
		var orientation = layout.Orientation == ItemsLayoutOrientation.Horizontal
			? Gtk.Orientation.Horizontal : Gtk.Orientation.Vertical;
		if (_gridView.GetOrientation() != orientation)
		{
			_gridView.SetOrientation(orientation);
			foreach (var entry in _realizedViews.Values.ToArray())
				SizeRowView(entry.View);
			foreach (var (row, entry) in _specialViews)
				if (row != EmptyRow && entry.Item != null)
					SizeRowView(entry.View);
		}
		if (_emptyRowBox is { } box && box.GetParent() != null)
			OnViewportAllocated(PlatformView.GetAllocatedWidth(), PlatformView.GetAllocatedHeight());
	}

	static void EnsureSurfaceCss()
	{
		if (_surfaceCssProvider != null || Gdk.Display.GetDefault() is not { } display)
			return;

		var provider = Gtk.CssProvider.New();
		// A display-level rule avoids retaining retired list StyleContexts and
		// cannot confuse a recycled widget address with a previously styled list.
		provider.LoadFromString("listview.maui-collectionview-surface, gridview.maui-collectionview-surface { background: none; }");
		Gtk.StyleContext.AddProviderForDisplay(display, provider, Gtk.Constants.STYLE_PROVIDER_PRIORITY_APPLICATION);
		_surfaceCssProvider = provider;
	}

	Gtk.SignalListItemFactory BuildStringFactory()
	{
		var factory = Gtk.SignalListItemFactory.New();
		factory.OnSetup += OnStringSetup;
		factory.OnBind += OnStringBind;
		factory.OnBind += OnItemBound;
		factory.OnUnbind += OnItemUnbound;
		return factory;
	}

	void OnStringSetup(Gtk.SignalListItemFactory sender, Gtk.SignalListItemFactory.SetupSignalArgs args)
	{
		var listItem = (Gtk.ListItem)args.Object;
		var label = CreateItemLabel(string.Empty);
		label.AccessibleRole = Gtk.AccessibleRole.ListItem;

		// Add a one-time CSS provider for group header styling via CSS class
		var cssProvider = Gtk.CssProvider.New();
		cssProvider.LoadFromString("label.group-header { font-weight: bold; font-size: 13px; }");
		label.GetStyleContext().AddProvider(cssProvider, Gtk.Constants.STYLE_PROVIDER_PRIORITY_APPLICATION);

		listItem.SetChild(label);
	}

	void OnStringBind(Gtk.SignalListItemFactory sender, Gtk.SignalListItemFactory.BindSignalArgs args)
	{
		var listItem = (Gtk.ListItem)args.Object;
		var label = (Gtk.Label)listItem.GetChild()!;
		var item = (Gtk.StringObject)listItem.GetItem()!;
		var idx = (int)listItem.GetPosition();

		label.SetText(item.GetString());

		// Toggle group header style via CSS class (avoids accumulating providers)
		if (_groupHeaderIndices.Contains(idx))
			label.AddCssClass("group-header");
		else
			label.RemoveCssClass("group-header");
	}

	static Gtk.Label CreateItemLabel(string text)
	{
		var label = Gtk.Label.New(text);
		label.SetHalign(Gtk.Align.Start);
		label.SetXalign(0f);
		label.SetMarginStart(12);
		label.SetMarginEnd(12);
		label.SetMarginTop(8);
		label.SetMarginBottom(8);
		return label;
	}

	Gtk.SignalListItemFactory BuildTemplateFactory()
	{
		var factory = Gtk.SignalListItemFactory.New();
		factory.OnBind += OnTemplateBind;
		factory.OnBind += OnItemBound;
		factory.OnUnbind += OnTemplateUnbind;
		factory.OnUnbind += OnItemUnbound;
		factory.OnTeardown += OnTemplateTeardown;
		return factory;
	}

	void OnTemplateBind(Gtk.SignalListItemFactory sender, Gtk.SignalListItemFactory.BindSignalArgs args)
	{
		var listItem = (Gtk.ListItem)args.Object;
		RemoveRealizedView(listItem);

		var idx = (int)listItem.GetPosition();
		if (idx < 0 || idx >= _items.Count) return;
		var dataItem = _items[idx];

		if (VirtualView is not CollectionView collectionView)
			return;

		// List items recycle, so reset what a Header, Footer or EmptyView row turned off.
		var isSpecialRow = dataItem is SpecialRow;
		listItem.SetSelectable(!isSpecialRow);
		listItem.SetActivatable(!isSpecialRow);

		if (dataItem is SpecialRow specialRow)
		{
			BindSpecialRow(collectionView, specialRow, listItem);
			return;
		}

		// Check if this is a group header
		if (_groupHeaderIndices.Contains(idx))
		{
			var headerWidget = BuildGroupHeader(collectionView, dataItem, listItem);
			listItem.SetChild(headerWidget);
			return;
		}

		if (collectionView.ItemTemplate == null)
		{
			var label = CreateItemLabel(dataItem?.ToString() ?? string.Empty);
			label.AccessibleRole = Gtk.AccessibleRole.ListItem;
			listItem.SetChild(label);
			return;
		}

		try
		{
			var (nativeWidget, measuredHeight) = InflateTemplate(collectionView, dataItem, listItem);
			if (nativeWidget != null)
				listItem.SetChild(nativeWidget);
		}
		catch (Exception ex)
		{
			RemoveRealizedView(listItem);
			var fallback = Gtk.Label.New(dataItem?.ToString() ?? "(error)");
			fallback.SetHalign(Gtk.Align.Start);
			fallback.SetMarginStart(12);
			listItem.SetChild(fallback);
			Console.WriteLine($"[CollectionView] ItemTemplate error: {ex.Message}");
		}
	}

	void OnTemplateUnbind(Gtk.SignalListItemFactory sender, Gtk.SignalListItemFactory.UnbindSignalArgs args)
	{
		var listItem = (Gtk.ListItem)args.Object;
		if (listItem.GetChild() is { } child && _templateAllocations.Remove(child, out var observer))
			observer.Dispose();
		RemoveRealizedView(listItem);
	}

	void OnTemplateTeardown(Gtk.SignalListItemFactory sender, Gtk.SignalListItemFactory.TeardownSignalArgs args)
	{
		RemoveRealizedView((Gtk.ListItem)args.Object);
	}

	void OnItemBound(Gtk.SignalListItemFactory sender, Gtk.SignalListItemFactory.BindSignalArgs args)
	{
		var item = (Gtk.ListItem)args.Object;
		_boundItems[item.Handle.DangerousGetHandle()] = item;
		_viewportObserver?.Invalidate();
	}

	void OnItemUnbound(Gtk.SignalListItemFactory sender, Gtk.SignalListItemFactory.UnbindSignalArgs args)
	{
		_boundItems.Remove(args.Object.Handle.DangerousGetHandle());
		_viewportObserver?.Invalidate();
	}

	void QueueRemainingItemsCheck()
	{
		if (_remainingItemsCheckSource != 0 ||
			(!_remainingItemsSourceChanged && VirtualView is not CollectionView { RemainingItemsThreshold: >= 0 }))
			return;

		// Run after GTK has committed allocations, not inside a factory or scroll callback:
		// the command may synchronously replace the source/model.
		_remainingItemsCheckSource = GLib.Functions.IdleAdd(GLib.Constants.PRIORITY_DEFAULT_IDLE, () =>
		{
			_remainingItemsCheckSource = 0;
			if (_scrollUpdate != null || _modelResetPending || _pendingScrollTo != null)
			{
				_viewportObserver?.Invalidate();
				return false;
			}
			_remainingItemsSourceChanged = false;
			if (_remainingItemsScrollPending)
			{
				_remainingItemsScrollPending = false;
				CheckRemainingItemsThreshold();
			}
			return false;
		});
	}

	void CheckRemainingItemsThreshold()
	{
		if (VirtualView is not CollectionView collection || collection.RemainingItemsThreshold < 0 ||
			!PlatformView.GetMapped())
			return;

		int count = _dataRows.Count - _groupHeaderIndices.Count;
		int lastVisible = -1;
		var viewport = GetItemsViewport();
		using var point = Graphene.Point.Alloc();
		point.Init(0, 0);
		foreach (var item in _boundItems.Values)
		{
			int position = (int)item.GetPosition();
			if (position >= 0 && position < _items.Count && _items[position] is not SpecialRow &&
				!_groupHeaderIndices.Contains(position) && item.GetChild() is { } child &&
				child.GetMapped() && child.GetAllocatedWidth() > 0 && child.GetAllocatedHeight() > 0 &&
				child.ComputePoint(PlatformView, point, out var origin) &&
				origin.X < viewport.Width && origin.X + child.GetAllocatedWidth() > 0 &&
				origin.Y < viewport.Height && origin.Y + child.GetAllocatedHeight() > 0)
			{
				int index = position - _headerRowCount - _groupHeaderIndices.Count(header => header < position);
				lastVisible = Math.Max(lastVisible, index);
			}
		}

		bool reached = count > 0 && lastVisible >= 0 &&
			lastVisible >= count - 1 - collection.RemainingItemsThreshold;
		if (!reached)
			_remainingItemsThresholdReached = false;
		else if (!_remainingItemsThresholdReached)
		{
			_remainingItemsThresholdReached = true;
			collection.SendRemainingItemsThresholdReached();
		}
	}

	void DisconnectFactory()
	{
		if (_factory == null)
			return;
		// SetFactory(null) must run first so GTK can still unbind realized rows.
		// Only then disconnect the closures before releasing our factory owner.
		_factory.OnSetup -= OnStringSetup;
		_factory.OnBind -= OnStringBind;
		_factory.OnBind -= OnTemplateBind;
		_factory.OnBind -= OnItemBound;
		_factory.OnUnbind -= OnTemplateUnbind;
		_factory.OnUnbind -= OnItemUnbound;
		_factory.OnTeardown -= OnTemplateTeardown;
		_factory = null;
	}

	void RemoveRealizedView(Gtk.ListItem listItem)
	{
		foreach (var pair in _boundSpecialRows.Where(pair =>
			pair.Value.Handle.DangerousGetHandle() == listItem.Handle.DangerousGetHandle()).ToArray())
			_boundSpecialRows.Remove(pair.Key);
		if (_realizedViews.Remove(listItem.Handle.DangerousGetHandle(), out var entry))
		{
			entry.Owner.RemoveLogicalChild(entry.View);
			listItem.SetChild(null);
			entry.View.DisconnectHandlers();
			return;
		}
		listItem.SetChild(null);
	}

	void ClearRealizedViews()
	{
		_boundSpecialRows.Clear();
		var entries = _realizedViews.Values.ToArray();
		_realizedViews.Clear();
		foreach (var entry in entries)
		{
			entry.Owner.RemoveLogicalChild(entry.View);
			entry.Item.SetChild(null);
			entry.View.DisconnectHandlers();
		}
	}

	Gtk.Widget BuildGroupHeader(CollectionView collectionView, object? groupData, Gtk.ListItem listItem)
	{
		// Try GroupHeaderTemplate first — inflate via handler pipeline
		if (collectionView.GroupHeaderTemplate != null && MauiContext != null)
		{
			try
			{
				var content = collectionView.GroupHeaderTemplate.CreateContent();
				if (content is View mauiView)
				{
					mauiView.BindingContext = groupData;
					return InflateView(mauiView, collectionView, listItem).widget;
				}
			}
			catch (Exception ex)
			{
				RemoveRealizedView(listItem);
				Console.WriteLine($"[CollectionView] GroupHeaderTemplate error: {ex.Message}");
			}
		}

		// Default group header: bold label with separator
		var headerBox = Gtk.Box.New(Gtk.Orientation.Vertical, 2);
		headerBox.SetHexpand(true);
		headerBox.SetSizeRequest(-1, 36);

		var label = Gtk.Label.New(groupData?.ToString() ?? "Group");
		label.SetHalign(Gtk.Align.Start);
		label.SetMarginStart(12);
		label.SetMarginTop(8);
		label.SetMarginBottom(4);
		var cssProvider = Gtk.CssProvider.New();
		cssProvider.LoadFromString("label { font-weight: bold; font-size: 13px; color: @theme_selected_bg_color; }");
		label.GetStyleContext().AddProvider(cssProvider, Gtk.Constants.STYLE_PROVIDER_PRIORITY_APPLICATION);
		headerBox.Append(label);

		var sep = Gtk.Separator.New(Gtk.Orientation.Horizontal);
		headerBox.Append(sep);

		return headerBox;
	}

	sealed class SpecialRow(string name)
	{
		public override string ToString() => name;
	}

	static readonly SpecialRow HeaderRow = new("Header");
	static readonly SpecialRow FooterRow = new("Footer");
	static readonly SpecialRow EmptyRow = new("EmptyView");

	static bool HasContent(object? content, DataTemplate? template) => content != null || template != null;

	static bool NeedsTemplateFactory(CollectionView? cv) => cv != null &&
		(cv.ItemTemplate != null || cv.GroupHeaderTemplate != null
			|| HasContent(cv.Header, cv.HeaderTemplate)
			|| HasContent(cv.Footer, cv.FooterTemplate)
			|| HasContent(cv.EmptyView, cv.EmptyViewTemplate));

	static (object? Content, DataTemplate? Template) GetSpecialRowContent(CollectionView cv, SpecialRow row)
	{
		if (row == HeaderRow)
			return (cv.Header, cv.HeaderTemplate);
		if (row == FooterRow)
			return (cv.Footer, cv.FooterTemplate);
		return (cv.EmptyView, cv.EmptyViewTemplate);
	}

	sealed class SpecialRowView(View view, CollectionView owner, object source)
	{
		public View View { get; } = view;
		public CollectionView Owner { get; } = owner;
		// The Header/Footer/EmptyView value, or its template and content, the view was made from.
		public object Source { get; } = source;
		public Gtk.ListItem? Item { get; set; }
	}

	const string EmptyRowCssClass = "maui-collectionview-empty-row";

	void BindSpecialRow(CollectionView collectionView, SpecialRow row, Gtk.ListItem listItem)
	{
		try
		{
			if (!_specialViews.ContainsKey(row))
				UpdateSpecialView(collectionView, row);

			Gtk.Widget? widget = null;
			if (_specialViews.TryGetValue(row, out var entry))
			{
				// Rows recycle: take the view from wherever it was shown last.
				if (entry.View.Handler?.MauiContext == MauiContext && entry.View.Handler?.PlatformView is Gtk.Widget current)
					DetachSpecialWidget(entry, current);
				widget = row == EmptyRow ? BuildEmptyRow(entry.View, null) : SizeRowView(entry.View).widget;
				entry.Item = listItem;
			}
			else if (GetSpecialRowContent(collectionView, row).Content is { } content and not View)
			{
				var label = CreateItemLabel(content.ToString() ?? string.Empty);
				if (row == EmptyRow)
				{
					label.SetHalign(Gtk.Align.Center);
					label.SetXalign(0.5f);
					label.SetWrap(true);
					label.SetJustify(Gtk.Justification.Center);
					label.SetMarginTop(24);
					label.SetMarginBottom(24);
					widget = BuildEmptyRow(null, label);
				}
				else
				{
					widget = label;
				}
			}

			listItem.SetChild(widget);
			_boundSpecialRows[row] = listItem;
			_viewportObserver?.Invalidate();
		}
		catch (Exception ex)
		{
			RemoveRealizedView(listItem);
			Console.WriteLine($"[CollectionView] {row} error: {ex.Message}");
		}
	}

	void DetachSpecialWidget(SpecialRowView entry, Gtk.Widget widget)
	{
		if (widget.GetParent() is Gtk.Box box && box.HasCssClass(EmptyRowCssClass))
		{
			if (_templateAllocations.Remove(box, out var boxObserver))
				boxObserver.Dispose();
			box.Remove(widget);
		}
		else if (entry.Item?.GetChild() == widget)
		{
			if (_templateAllocations.Remove(widget, out var observer))
				observer.Dispose();
			entry.Item.SetChild(null);
		}
		entry.Item = null;
	}

	// Supplementary rows share the scrolling axis with EmptyView. Leave their
	// extent out of the empty row so an empty collection fits one viewport.
	Gtk.Box BuildEmptyRow(View? view, Gtk.Widget? label)
	{
		var box = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
		box.AddCssClass(EmptyRowCssClass);
		box.SetHexpand(true);
		UpdateEmptyRowSize(box);
		_emptyRowBox = box;

		if (view == null)
		{
			label!.SetValign(Gtk.Align.Center);
			label.SetVexpand(true);
			box.Append(label);
			return box;
		}

		if (MauiContext == null)
			throw new InvalidOperationException("MauiContext not set.");

		var nativeWidget = view.Handler?.MauiContext == MauiContext && view.Handler.PlatformView is Gtk.Widget existing
			? existing
			: (Gtk.Widget)view.ToPlatform(MauiContext);
		Platform.GtkLayoutPanel.MarkExternallyManaged(nativeWidget);
		DisableVexpandRecursive(nativeWidget);

		var fillWidth = view.HorizontalOptions.Alignment == LayoutAlignment.Fill;
		var fillHeight = view.VerticalOptions.Alignment == LayoutAlignment.Fill;
		nativeWidget.SetHalign(ToGtkAlign(view.HorizontalOptions.Alignment));
		nativeWidget.SetValign(ToGtkAlign(view.VerticalOptions.Alignment));
		nativeWidget.SetHexpand(fillWidth);
		// The row box only hands extra height to expanding children, so always expand and let
		// Valign place the EmptyView (Start, Center, End or Fill) within the viewport-tall row.
		nativeWidget.SetVexpand(true);

		var initialWidth = GetItemsViewport().Width;
		var initial = ((IView)view).Measure(initialWidth, double.PositiveInfinity);
		var initialViewWidth = Math.Min(initialWidth, (int)Math.Ceiling(initial.Width));
		var initialHeight = Math.Max((int)Math.Ceiling(initial.Height), 1);
		nativeWidget.SetSizeRequest(fillWidth ? -1 : initialViewWidth, initialHeight);
		box.Append(nativeWidget);

		_templateAllocations[box] = new GtkAllocationObserver(box, (width, height) =>
		{
			var generation = LayoutGeneration;
			UpdateEmptyRowSize(box, width);

			var measureWidth = Math.Min(width, GetItemsViewport().Width);
			if (!IsHorizontal && box.GetParent() is { } row)
				measureWidth = Math.Max(Math.Min(measureWidth, GetItemsViewport().Width
					- MeasureRowInsets(row, box, Gtk.Orientation.Horizontal, -1)
					- MeasureRowInsets(box, nativeWidget, Gtk.Orientation.Horizontal, -1)), 1);
			view.InvalidateMeasure();
			var measured = ((IView)view).Measure(measureWidth, double.PositiveInfinity);
			if (generation != LayoutGeneration || !_templateAllocations.ContainsKey(box))
				return;
			var viewWidth = fillWidth ? measureWidth : Math.Min(measureWidth, (int)Math.Ceiling(measured.Width));
			var viewHeight = Math.Max((int)Math.Ceiling(measured.Height), 1);
			((IView)view).Arrange(new Rect(0, 0, viewWidth, fillHeight ? Math.Max(viewHeight, height) : viewHeight));
			nativeWidget.SetSizeRequest(fillWidth ? -1 : viewWidth, viewHeight);
		}, null);

		return box;
	}

	static Gtk.Align ToGtkAlign(LayoutAlignment alignment) => alignment switch
	{
		LayoutAlignment.Start => Gtk.Align.Start,
		LayoutAlignment.Center => Gtk.Align.Center,
		LayoutAlignment.End => Gtk.Align.End,
		_ => Gtk.Align.Fill,
	};

	int EmptyRowHeight(int width = 0)
	{
		var height = GetItemsViewport().Height;
		if (width <= 0)
			width = ItemsWidget?.GetAllocatedWidth() ?? 400;
		if (width <= 0)
			width = 400;

		if (VirtualView is CollectionView collectionView)
		{
			height -= SpecialRowHeight(collectionView, HeaderRow, width);
			height -= SpecialRowHeight(collectionView, FooterRow, width);
		}

		return Math.Max(height, 0);
	}

	void UpdateEmptyRowSize(Gtk.Box box, int width = 0)
	{
		if (IsHorizontal)
		{
			var viewport = GetItemsViewport();
			var row = box.GetParent();
			var rowWidth = row == null ? 0 : MeasureRowInsets(row, box, Gtk.Orientation.Horizontal, -1);
			var rowHeight = row == null ? 0 : MeasureRowInsets(row, box, Gtk.Orientation.Vertical, -1);
			var availableWidth = viewport.Width - rowWidth;
			if (VirtualView is CollectionView collection)
				availableWidth -= SpecialRowWidth(collection, HeaderRow, viewport.Height)
					+ SpecialRowWidth(collection, FooterRow, viewport.Height);
			box.SetSizeRequest(Math.Max(availableWidth, 0), Math.Max(viewport.Height - rowHeight, 0));
			return;
		}
		var height = EmptyRowHeight(width);
		if (box.GetParent() is { } nativeRow)
			height = Math.Max(height - MeasureRowInsets(nativeRow, box, Gtk.Orientation.Vertical, -1), 0);
		box.SetSizeRequest(-1, height);
	}

	(int Width, int Height) GetItemsViewport()
	{
		var width = PlatformView?.GetHadjustment().GetPageSize() ?? 0;
		var height = PlatformView?.GetVadjustment().GetPageSize() ?? 0;
		return (width > 0 ? (int)Math.Floor(width) : Math.Max(PlatformView?.GetAllocatedWidth() ?? 0, 1),
			height > 0 ? (int)Math.Floor(height) : Math.Max(PlatformView?.GetAllocatedHeight() ?? 0, 1));
	}

	static int MeasureRowInsets(Gtk.Widget row, Gtk.Widget child, Gtk.Orientation orientation, int forSize)
	{
		row.Measure(orientation, forSize, out var rowMinimum, out _, out _, out _);
		child.Measure(orientation, forSize, out var childMinimum, out _, out _, out _);
		return Math.Max(rowMinimum - childMinimum, 0);
	}

	int SpecialRowWidth(CollectionView collection, SpecialRow row, int height)
	{
		if (MeasureBoundSpecialRow(row, Gtk.Orientation.Horizontal, height) is { } boundWidth)
			return boundWidth;
		if (_specialViews.TryGetValue(row, out var entry))
			return Math.Max((int)Math.Ceiling(((IView)entry.View).Measure(double.PositiveInfinity, height).Width), 20);
		var (content, _) = GetSpecialRowContent(collection, row);
		if (content == null || content is View)
			return 0;
		using var label = CreateItemLabel(content.ToString() ?? string.Empty);
		label.Measure(Gtk.Orientation.Horizontal, height, out _, out var naturalWidth, out _, out _);
		return naturalWidth;
	}

	int? MeasureBoundSpecialRow(SpecialRow row, Gtk.Orientation orientation, int forSize)
	{
		if (_boundSpecialRows.TryGetValue(row, out var item) &&
			item.GetChild()?.GetParent() is { } nativeRow)
		{
			nativeRow.Measure(orientation, forSize, out _, out var naturalSize, out _, out _);
			return naturalSize;
		}
		return null;
	}

	void OnViewportChanged(Gtk.Adjustment sender, EventArgs args) =>
		_viewportObserver?.Invalidate();

	void OnScrollValueChanged(Gtk.Adjustment sender, EventArgs args)
	{
		if (_remainingItemsSourceChanged)
		{
			// A source replacement can scroll back from a nonzero offset when it shrinks.
			var previous = ReferenceEquals(sender, _horizontalAdjustment)
				? _remainingItemsSourceHorizontalOffset : _remainingItemsSourceVerticalOffset;
			if (previous != 0 && sender.GetValue() != previous)
				_remainingItemsScrollPending = true;
		}
		else
			_remainingItemsScrollPending = VirtualView is CollectionView { RemainingItemsThreshold: >= 0 };
		_viewportObserver?.Invalidate();
	}

	int SpecialRowHeight(CollectionView collectionView, SpecialRow row, int width)
	{
		if (MeasureBoundSpecialRow(row, Gtk.Orientation.Vertical, width) is { } boundHeight)
			return boundHeight;
		if (_specialViews.TryGetValue(row, out var entry))
		{
			var measured = ((IView)entry.View).Measure(width, double.PositiveInfinity);
			return Math.Max((int)Math.Ceiling(measured.Height), 20);
		}

		var (content, _) = GetSpecialRowContent(collectionView, row);
		if (content == null || content is View)
			return 0;

		using var label = CreateItemLabel(content.ToString() ?? string.Empty);
		label.Measure(Gtk.Orientation.Vertical, width, out _, out var naturalHeight, out _, out _);
		return naturalHeight;
	}

	void OnViewportAllocated(int width, int height)
	{
		QueueScrollUpdate();
		if (_remainingItemsScrollPending || _remainingItemsSourceChanged)
			QueueRemainingItemsCheck();
		if (_emptyRowBox is { } box && box.GetParent() != null)
		{
			if (_gridView != null)
				foreach (var (row, entry) in _specialViews)
					if (row != EmptyRow && entry.Item != null)
						SizeRowView(entry.View);
			UpdateEmptyRowSize(box, width);
			if (_templateAllocations.TryGetValue(box, out var observer))
				observer.Invalidate();
		}
	}

	void CaptureScrollUpdate(CollectionView collection)
	{
		// A reset can report the retired model's adjustment until its first layout.
		if (_scrollUpdate != null || _pendingScrollTo != null)
			return;
		_scrollUpdateAttempts = 0;
		if (_modelResetPending && collection.ItemsUpdatingScrollMode != ItemsUpdatingScrollMode.KeepLastItemInView)
		{
			_scrollUpdate = new ScrollUpdate(ItemsUpdatingScrollMode.KeepScrollOffset, 0, null, -1, 0);
			_scrollUpdateUpper = double.NaN;
			return;
		}
		var adjustment = IsHorizontal ? _horizontalAdjustment : _verticalAdjustment;
		int first = -1;
		double firstOffset = double.PositiveInfinity;
		using var point = Graphene.Point.Alloc();
		point.Init(0, 0);
		foreach (var item in _boundItems.Values)
		{
			int index = (int)item.GetPosition();
			// GTK 4.14 can invalidate a selected child's allocation before the next layout.
			// Its native item row still has the committed viewport geometry.
			if (index >= 0 && index < _items.Count && item.GetChild() is { } child &&
				child.GetVisible() && child.GetMapped() && (child.GetParent() ?? child) is { } row &&
				row.ComputePoint(PlatformView, point, out var origin))
			{
				double offset = IsHorizontal ? origin.X : origin.Y;
				int extent = IsHorizontal ? row.GetAllocatedWidth() : row.GetAllocatedHeight();
				if (offset + extent > 0 && offset < (adjustment?.GetPageSize() ?? 0) &&
					(offset < firstOffset || offset == firstOffset && index < first))
				{
					first = index;
					firstOffset = offset;
				}
			}
		}
		_scrollUpdate = new ScrollUpdate(collection.ItemsUpdatingScrollMode, adjustment?.GetValue() ?? 0,
			first < 0 ? null : _items[first], first, first < 0 ? 0 : firstOffset);
		_scrollUpdateUpper = double.NaN;
	}

	void CancelScrollUpdate()
	{
		if (_scrollUpdateSource != 0)
			GLib.Functions.SourceRemove(_scrollUpdateSource);
		_scrollUpdateSource = 0;
		_scrollUpdate = null;
		// A pending ScrollTo or model reset needs another allocation report to requeue its restore.
		if (_pendingScrollTo != null || _modelResetPending)
			_viewportObserver?.Invalidate();
	}

	// Scroll restoration for collection changes, model resets and ScrollTo runs over several
	// idle passes after GTK allocates the new rows, and settles only when the geometry is stable.
	internal bool IsScrollRestorationPending =>
		_scrollUpdate != null || _pendingScrollTo != null || _modelResetPending || _scrollUpdateSource != 0;

	void QueueScrollUpdate()
	{
		if ((_scrollUpdate == null && !_modelResetPending && _pendingScrollTo == null) || _scrollUpdateSource != 0)
			return;
		_scrollUpdateSource = GLib.Functions.IdleAdd(GLib.Constants.PRIORITY_DEFAULT_IDLE, () =>
		{
			_scrollUpdateSource = 0;
			if (!PlatformView.GetMapped())
				return false;
			bool reset = _modelResetPending;
			_modelResetPending = false;
			if (_pendingScrollTo is { } request)
			{
				if (RestoreScrollRequest(request) && ReferenceEquals(_pendingScrollTo, request))
					_pendingScrollTo = null;
				_viewportObserver?.Invalidate();
				return false;
			}
			if (_scrollUpdate is not { } update)
			{
				if (reset)
					_viewportObserver?.Invalidate();
				return false;
			}
			if (RestoreScrollUpdate(update))
				_scrollUpdate = null;
			// Allocation-dependent observers must see the committed scroll position.
			_viewportObserver?.Invalidate();
			return false;
		});
	}

	bool RestoreScrollUpdate(ScrollUpdate update)
	{
		if (++_scrollUpdateAttempts > MaximumScrollAttempts)
			return true;
		var adjustment = IsHorizontal ? PlatformView.GetHadjustment() : PlatformView.GetVadjustment();
		double upper = adjustment.GetUpper();
		double target = update.Offset;
		if (update.Mode == ItemsUpdatingScrollMode.KeepLastItemInView)
			target = upper - adjustment.GetPageSize();
		else if (update.Mode == ItemsUpdatingScrollMode.KeepItemsInView && update.Index >= 0 && _items.Count > 0)
		{
			int index = Enumerable.Range(0, _items.Count).Where(index => SameItem(_items[index], update.Item))
				.OrderBy(index => Math.Abs(index - update.Index))
				.DefaultIfEmpty(Math.Min(update.Index, _items.Count - 1)).First();
			var bound = _boundItems.Values.Where(item => item.GetPosition() == (uint)index).ToArray();
			if (bound.Length > 0 && bound.All(item => item.GetChild() is not { } widget || !widget.GetVisible()))
				return ConfirmUnsized(ref _scrollUpdateUnsizedIndex, index);
			var child = BoundChild(index);
			if (child != null && (child.GetAllocatedWidth() <= 0 || child.GetAllocatedHeight() <= 0))
				return ConfirmUnsized(ref _scrollUpdateUnsizedIndex, index);
			_scrollUpdateUnsizedIndex = -1;
			var row = child?.GetParent() ?? child;
			using var point = Graphene.Point.Alloc();
			point.Init(0, 0);
			if (row == null || !row.GetMapped() || !row.ComputePoint(PlatformView, point, out var origin))
			{
				_listView?.ScrollTo((uint)index, Gtk.ListScrollFlags.None, null);
				_gridView?.ScrollTo((uint)index, Gtk.ListScrollFlags.None, null);
				return false;
			}
			target = adjustment.GetValue() + (IsHorizontal ? origin.X : origin.Y) - update.ItemOffset;
		}
		target = Math.Clamp(target, adjustment.GetLower(), Math.Max(adjustment.GetLower(), upper - adjustment.GetPageSize()));
		adjustment.SetValue(target);
		bool settled = upper == _scrollUpdateUpper && Math.Abs(adjustment.GetValue() - target) <= 1;
		_scrollUpdateUpper = upper;
		return settled;
	}

	// A pass can run before GTK lays out the rows a change rebound, whose new template views are
	// still unallocated. Treat a hidden or zero-size target as final only when the next pass, with no
	// change in between, still sees it.
	static bool ConfirmUnsized(ref int unsizedIndex, int index)
	{
		bool confirmed = unsizedIndex == index;
		unsizedIndex = index;
		return confirmed;
	}

	int ResolveScrollRequest(ScrollRequest request)
	{
		if (_items.Count == 0)
			return -1;
		var matches = Enumerable.Range(0, _items.Count).Where(index => request.KeepStart
			? _items[index] is not SpecialRow && !_groupHeaderIndices.Contains(index)
			: SameItem(_items[index], request.Item));
		return request.KeepStart
			? matches.DefaultIfEmpty(0).First()
			: matches.OrderBy(index => Math.Abs(index - request.Index))
				.DefaultIfEmpty(Math.Min(request.Index, _items.Count - 1)).First();
	}

	Gtk.Widget? BoundChild(int index) => _boundItems.Values
		.Where(item => item.GetPosition() == (uint)index).Select(item => item.GetChild())
		.FirstOrDefault(child => child?.GetMapped() == true);

	void IssueScrollRequest()
	{
		if (_pendingScrollTo is not { } request)
			return;
		int index = ResolveScrollRequest(request);
		if (index < 0)
			return;
		_pendingScrollTo = request with { IssuedIndex = index, LastUpper = double.NaN };
		_scrollRequestUnsizedIndex = -1;
		_listView?.ScrollTo((uint)index, Gtk.ListScrollFlags.None, null);
		_gridView?.ScrollTo((uint)index, Gtk.ListScrollFlags.None, null);
		_viewportObserver?.Invalidate();
	}

	bool RestoreScrollRequest(ScrollRequest request)
	{
		if (++request.Attempts > MaximumScrollAttempts)
			return true;
		var adjustment = IsHorizontal ? PlatformView.GetHadjustment() : PlatformView.GetVadjustment();
		int index = ResolveScrollRequest(request);
		if (index < 0)
		{
			adjustment.SetValue(adjustment.GetLower());
			return true;
		}
		if (index != request.IssuedIndex)
		{
			IssueScrollRequest();
			return false;
		}
		var bound = _boundItems.Values.Where(item => item.GetPosition() == (uint)index).ToArray();
		if (bound.Length > 0 && bound.All(item => item.GetChild() is not { } widget || !widget.GetVisible()))
			return ConfirmUnsized(ref _scrollRequestUnsizedIndex, index);
		var child = BoundChild(index);
		var row = child?.GetParent() ?? child;
		if (child != null && (child.GetAllocatedWidth() <= 0 || child.GetAllocatedHeight() <= 0))
			return ConfirmUnsized(ref _scrollRequestUnsizedIndex, index);
		_scrollRequestUnsizedIndex = -1;
		using var point = Graphene.Point.Alloc();
		point.Init(0, 0);
		if (row == null || !row.GetMapped() || row.GetAllocatedWidth() <= 0 || row.GetAllocatedHeight() <= 0 ||
			!row.ComputePoint(PlatformView, point, out var origin))
		{
			IssueScrollRequest();
			return false;
		}
		double offset = IsHorizontal ? origin.X : origin.Y;
		double extent = IsHorizontal ? row.GetAllocatedWidth() : row.GetAllocatedHeight();
		double page = adjustment.GetPageSize();
		double target = adjustment.GetValue();
		if (request.KeepStart && target + offset + extent <= page)
			target = adjustment.GetLower();
		else
			target += request.Position switch
			{
				ScrollToPosition.Start => offset,
				ScrollToPosition.Center => offset - (page - extent) / 2,
				ScrollToPosition.End => offset + extent - page,
				_ when extent > page => offset > 0 ? offset : Math.Min(offset + extent - page, 0),
				_ => offset < 0 ? offset : Math.Max(offset + extent - page, 0),
			};
		target = Math.Clamp(target, adjustment.GetLower(),
			Math.Max(adjustment.GetLower(), adjustment.GetUpper() - page));
		adjustment.SetValue(target);
		bool settled = adjustment.GetUpper() == request.LastUpper && Math.Abs(adjustment.GetValue() - target) <= 1;
		request.LastUpper = adjustment.GetUpper();
		return settled;
	}

	// Creates the view for a Header, Footer or EmptyView, or keeps the current one when its source
	// hasn't changed. A View value wins over a template, like on Windows.
	void UpdateSpecialView(CollectionView collectionView, SpecialRow row)
	{
		var (content, template) = GetSpecialRowContent(collectionView, row);
		object? source = content is View ? content : template != null ? (template, content) : null;

		_specialViews.TryGetValue(row, out var current);
		if (current != null && current.Owner == collectionView && Equals(current.Source, source))
			return;
		if (current != null)
			ReleaseSpecialView(row, current);
		if (source == null)
			return;

		var view = content as View;
		if (view == null)
		{
			try
			{
				var selected = template is DataTemplateSelector selector ? selector.SelectTemplate(content, collectionView) : template;
				view = selected?.CreateContent() as View;
			}
			catch (Exception ex)
			{
				Console.WriteLine($"[CollectionView] {row} template error: {ex.Message}");
			}
			if (view == null)
				return;
			// Without content, a template inherits the CollectionView's BindingContext, like the other platforms.
			if (content != null)
				view.BindingContext = content;
		}

		collectionView.AddLogicalChild(view);
		_specialViews[row] = new SpecialRowView(view, collectionView, source);
	}

	void ReleaseSpecialView(SpecialRow row, SpecialRowView entry)
	{
		_specialViews.Remove(row);
		if (entry.View.Handler?.PlatformView is Gtk.Widget widget)
			DetachSpecialWidget(entry, widget);
		entry.Owner.RemoveLogicalChild(entry.View);
		entry.View.DisconnectHandlers();
	}

	void ReleaseSpecialViews()
	{
		foreach (var (row, entry) in _specialViews.ToArray())
			ReleaseSpecialView(row, entry);
	}

	object? DataItemAt(int index) =>
		index >= 0 && index < _items.Count && _items[index] is not SpecialRow ? _items[index] : null;

	void ReloadRows(CollectionView collectionView)
	{
		if (ItemsWidget == null)
			return;
		if (_usesTemplateFactory != NeedsTemplateFactory(collectionView))
		{
			RebuildListView();
			MapItemsLayout(this, collectionView);
			MapAccessibility(this, collectionView);
		}
		else if (Equals(_specialRowState, GetSpecialRowState(collectionView)))
		{
			return;
		}
		PopulateRows(collectionView);
	}

	static (object?, object?, object?, object?, object?, object?) GetSpecialRowState(CollectionView cv) =>
		(cv.Header, cv.HeaderTemplate, cv.Footer, cv.FooterTemplate, cv.EmptyView, cv.EmptyViewTemplate);

	/// <summary>
	/// Inflates a DataTemplate item using the standard MAUI handler pipeline.
	/// Each view gets its proper handler (BorderHandler, LayoutHandler, etc.)
	/// rather than being manually reconstructed as GTK widgets.
	/// </summary>
	(Gtk.Widget? widget, int height) InflateTemplate(CollectionView collectionView, object? dataItem, Gtk.ListItem listItem)
	{
		var template = collectionView.ItemTemplate;
		var content = template is DataTemplateSelector selector
			? selector.SelectTemplate(dataItem, collectionView)?.CreateContent()
			: template?.CreateContent();

		if (content is not View mauiView)
			return (null, 0);

		mauiView.BindingContext = dataItem;
		return InflateView(mauiView, collectionView, listItem);
	}

	/// <summary>
	/// Converts a MAUI View to a native GTK widget using ToPlatform, then measures
	/// and sizes it so GTK's layout engine gives the row correct height.
	/// </summary>
	(Gtk.Widget widget, int height) InflateView(View mauiView, CollectionView owner, Gtk.ListItem listItem)
	{
		if (MauiContext == null)
			throw new InvalidOperationException("MauiContext not set.");

		_realizedViews[listItem.Handle.DangerousGetHandle()] = (listItem, owner, mauiView);
		owner.AddLogicalChild(mauiView);
		return SizeRowView(mauiView);
	}

	(Gtk.Widget widget, int height) SizeRowView(View mauiView)
	{
		if (MauiContext == null)
			throw new InvalidOperationException("MauiContext not set.");

		var widthConstraint = ItemsWidget?.GetAllocatedWidth() ?? 400;
		if (widthConstraint <= 0) widthConstraint = 400;
		if (_gridView != null && PlatformView?.GetHadjustment().GetPageSize() is > 0 and var pageWidth)
			widthConstraint = (int)pageWidth;
		if (VirtualView is CollectionView { ItemsLayout: GridItemsLayout { Orientation: ItemsLayoutOrientation.Vertical } verticalGrid })
			widthConstraint /= _dataRows.Count == 0 ? 1 : Math.Max(verticalGrid.Span, 1);

		// Use the standard MAUI handler pipeline to create native widget. A Header, Footer or
		// EmptyView view keeps its handler while rows recycle, so reuse its platform view.
		var nativeWidget = mauiView.Handler?.MauiContext == MauiContext && mauiView.Handler.PlatformView is Gtk.Widget existing
			? existing
			: (Gtk.Widget)mauiView.ToPlatform(MauiContext);

		// Mark all GtkLayoutPanels in this tree as externally managed
		// so LayoutHandler's idle/tick callbacks don't override our sizing
		Platform.GtkLayoutPanel.MarkExternallyManaged(nativeWidget);

		if (VirtualView is CollectionView { ItemsLayout: GridItemsLayout { Orientation: ItemsLayoutOrientation.Horizontal } grid })
			return SizeHorizontalRowView(mauiView, nativeWidget, _dataRows.Count == 0 ? 1 : grid.Span);
		if (IsHorizontal)
			return SizeHorizontalRowView(mauiView, nativeWidget);

		if (_gridView != null && nativeWidget.GetParent() is { } rowWidget)
			widthConstraint = Math.Max(widthConstraint - MeasureRowInsets(rowWidget, nativeWidget, Gtk.Orientation.Horizontal, -1), 1);

		// Measure through MAUI's cross-platform layout to get desired size
		var desiredSize = mauiView.Measure(widthConstraint, double.PositiveInfinity);
		var height = Math.Max((int)desiredSize.Height, 20);
		if (_gridView != null)
		{
			// Refresh natural cell extents too; GTK can otherwise keep the old
			// header/footer width when the viewport becomes narrower.
			((IView)mauiView).Arrange(new Rect(0, 0, widthConstraint, height));
			nativeWidget.QueueResize();
		}

		DisableVexpandRecursive(nativeWidget);
		nativeWidget.SetSizeRequest(-1, height);
		nativeWidget.SetHexpand(true);

		// GTK owns row width. A fixed width request would pin the initial allocation
		// and keep cards clipped after narrowing the viewport.
		if (_templateAllocations.Remove(nativeWidget, out var previousObserver))
			previousObserver.Dispose();
		_templateAllocations[nativeWidget] = new GtkAllocationObserver(nativeWidget, (width, _) =>
		{
			var generation = LayoutGeneration;
			mauiView.InvalidateMeasure();
			if (generation != LayoutGeneration || !_templateAllocations.ContainsKey(nativeWidget))
				return;
			var view = (IView)mauiView;
			var measured = view.Measure(width, double.PositiveInfinity);
			if (generation != LayoutGeneration || !_templateAllocations.ContainsKey(nativeWidget))
				return;
			var rowHeight = Math.Max((int)Math.Ceiling(measured.Height), 20);
			view.Arrange(new Rect(0, 0, width, rowHeight));
			if (generation == LayoutGeneration && _templateAllocations.ContainsKey(nativeWidget))
				nativeWidget.SetSizeRequest(-1, rowHeight);
		}, MauiContext.Services.GetService(typeof(Microsoft.Extensions.Logging.ILoggerFactory)) is
			Microsoft.Extensions.Logging.ILoggerFactory factory ? factory.CreateLogger(GetType().FullName!) : null);

		return (nativeWidget, height);
	}

	bool IsHorizontal => VirtualView is CollectionView { ItemsLayout: ItemsLayout { Orientation: ItemsLayoutOrientation.Horizontal } };

	(Gtk.Widget widget, int height) SizeHorizontalRowView(View mauiView, Gtk.Widget nativeWidget, int span = 1)
	{
		var viewportHeight = PlatformView?.GetAllocatedHeight() ?? 0;
		if (_gridView != null && PlatformView?.GetVadjustment().GetPageSize() is > 0 and var pageHeight)
			viewportHeight = (int)pageHeight;
		viewportHeight /= Math.Max(span, 1);
		var desired = ((IView)mauiView).Measure(double.PositiveInfinity,
			viewportHeight > 0 ? viewportHeight : double.PositiveInfinity);
		var itemWidth = Math.Max((int)Math.Ceiling(desired.Width), 20);
		if (_gridView != null && viewportHeight > 0)
		{
			var rowHeight = nativeWidget.GetParent() is { } row ? MeasureRowInsets(row, nativeWidget, Gtk.Orientation.Vertical, -1) : 0;
			((IView)mauiView).Arrange(new Rect(0, 0, itemWidth, Math.Max(viewportHeight - rowHeight, 1)));
			nativeWidget.QueueResize();
		}
		DisableVexpandRecursive(nativeWidget);
		nativeWidget.SetHexpand(false);
		nativeWidget.SetVexpand(true);
		// GtkLayoutPanel is externally arranged; GTK cannot infer its natural
		// width. Publish MAUI's measured extent on the scrolling axis.
		nativeWidget.SetSizeRequest(itemWidth, -1);
		if (_templateAllocations.Remove(nativeWidget, out var previousObserver))
			previousObserver.Dispose();
		_templateAllocations[nativeWidget] = new GtkAllocationObserver(nativeWidget, (_, height) =>
		{
			var generation = LayoutGeneration;
			mauiView.InvalidateMeasure();
			if (generation != LayoutGeneration || !_templateAllocations.ContainsKey(nativeWidget))
				return;
			var view = (IView)mauiView;
			var measured = view.Measure(double.PositiveInfinity, height);
			if (generation != LayoutGeneration || !_templateAllocations.ContainsKey(nativeWidget))
				return;
			var width = Math.Max((int)Math.Ceiling(measured.Width), 20);
			view.Arrange(new Rect(0, 0, width, height));
			if (generation == LayoutGeneration && _templateAllocations.ContainsKey(nativeWidget))
				nativeWidget.SetSizeRequest(width, -1);
		}, MauiContext?.Services.GetService(typeof(Microsoft.Extensions.Logging.ILoggerFactory)) is
			Microsoft.Extensions.Logging.ILoggerFactory factory ? factory.CreateLogger(GetType().FullName!) : null);
		return (nativeWidget, Math.Max((int)Math.Ceiling(desired.Height), 20));
	}

	void ClearTemplateAllocations()
	{
		foreach (var observer in _templateAllocations.Values)
			observer.Dispose();
		_templateAllocations.Clear();
	}

	static void DisableVexpandRecursive(Gtk.Widget widget)
	{
		widget.SetVexpand(false);
		if (widget is Gtk.Fixed fixedContainer)
		{
			var child = fixedContainer.GetFirstChild();
			while (child != null)
			{
				DisableVexpandRecursive(child);
				child = child.GetNextSibling();
			}
		}
	}

	protected override void ConnectHandler(Gtk.ScrolledWindow platformView)
	{
		base.ConnectHandler(platformView);
		HookSelectionChanged();

		if (VirtualView is CollectionView cv)
			cv.ScrollToRequested += OnScrollToRequested;

		_viewportObserver = new GtkAllocationObserver(platformView, OnViewportAllocated, null);
		_horizontalAdjustment = platformView.GetHadjustment();
		_verticalAdjustment = platformView.GetVadjustment();
		_horizontalAdjustment.OnChanged += OnViewportChanged;
		_verticalAdjustment.OnChanged += OnViewportChanged;
		_horizontalAdjustment.OnValueChanged += OnScrollValueChanged;
		_verticalAdjustment.OnValueChanged += OnScrollValueChanged;
	}

	protected override void DisconnectHandler(Gtk.ScrolledWindow platformView)
	{
		_collectionEpoch++;
		_collectionChanges.Clear();
		CancelScrollUpdate();
		_pendingScrollTo = null;
		_modelResetPending = false;
		if (VirtualView is CollectionView cv)
			cv.ScrollToRequested -= OnScrollToRequested;

		_viewportObserver?.Dispose();
		_viewportObserver = null;
		if (_remainingItemsCheckSource != 0)
			GLib.Functions.SourceRemove(_remainingItemsCheckSource);
		_remainingItemsCheckSource = 0;
		if (_horizontalAdjustment != null)
		{
			_horizontalAdjustment.OnChanged -= OnViewportChanged;
			_horizontalAdjustment.OnValueChanged -= OnScrollValueChanged;
		}
		if (_verticalAdjustment != null)
		{
			_verticalAdjustment.OnChanged -= OnViewportChanged;
			_verticalAdjustment.OnValueChanged -= OnScrollValueChanged;
		}
		_horizontalAdjustment = null;
		_verticalAdjustment = null;
		_emptyRowBox = null;
		UnhookCollectionChanged();
		_mappedSource = null;
		_hasMappedSource = false;
		if (_observedLayout != null)
			_observedLayout.PropertyChanged -= OnItemsLayoutChanged;
		_observedLayout = null;
		UnhookSelectionChanged();
		SetItemsModel(null);
		_listView?.SetFactory(null);
		_gridView?.SetFactory(null);
		ClearRealizedViews();
		DisconnectFactory();
		_boundItems.Clear();
		(_selectionModel as IDisposable)?.Dispose();
		_selectionModel = null;
		_model?.Dispose();
		_model = null;
		_remainingItemsThresholdReached = false;
		_remainingItemsScrollPending = false;
		_remainingItemsSourceChanged = false;
		ReleaseSpecialViews();
		ClearTemplateAllocations();

		base.DisconnectHandler(platformView);
	}

	void OnScrollToRequested(object? sender, ScrollToRequestEventArgs e)
	{
		_remainingItemsSourceChanged = false;
		if (ItemsWidget == null)
			return;

		int index = -1;

		if (e.Mode == ScrollToMode.Position)
		{
			var dataIndex = e.Index;
			if (e.GroupIndex >= 0)
			{
				if (VirtualView is not CollectionView { IsGrouped: true })
					return;

				var groupHeaders = _dataRows
					.Select((row, rowIndex) => (row.IsGroupHeader, rowIndex))
					.Where(row => row.IsGroupHeader)
					.Select(row => row.rowIndex)
					.ToList();
				if (e.GroupIndex >= groupHeaders.Count)
					return;

				var groupStart = groupHeaders[e.GroupIndex] + 1;
				var groupEnd = e.GroupIndex + 1 < groupHeaders.Count ? groupHeaders[e.GroupIndex + 1] : _dataRows.Count;
				if (e.Index < 0 || groupStart + e.Index >= groupEnd)
					return;
				dataIndex = groupStart + e.Index;
			}
			else if (e.Index < 0 || e.Index >= _dataRows.Count)
			{
				return;
			}

			index = dataIndex + _headerRowCount;
		}
		else if (e.Item != null)
		{
			index = _items.IndexOf(e.Item);
		}

		if (index < 0 || index >= _items.Count)
			return;

		CancelScrollUpdate();
		_modelResetPending = false;
		bool keepStart = e.Mode == ScrollToMode.Position && e.Index == 0 && e.GroupIndex <= 0 &&
			e.ScrollToPosition == ScrollToPosition.MakeVisible;
		_pendingScrollTo = new ScrollRequest(_items[index], index, e.ScrollToPosition, keepStart, -1);
		IssueScrollRequest();
	}

	public override Size GetDesiredSize(double widthConstraint, double heightConstraint)
	{
		var ve = VirtualView as Microsoft.Maui.Controls.View;

		// A scrollable view fills the width it's given. Echoing its own allocated width would
		// keep the first (often 1px) allocation forever when the parent sizes to its content.
		double width;
		if (ve != null && ve.WidthRequest >= 0)
			width = ve.WidthRequest;
		else if (!double.IsInfinity(widthConstraint))
			width = widthConstraint;
		else
			width = Math.Max(PlatformView.GetAllocatedWidth(), 1);
		width = Math.Min(width, widthConstraint);

		// Honour explicit HeightRequest
		if (ve != null && ve.HeightRequest >= 0)
			return new Size(width, Math.Min(ve.HeightRequest, heightConstraint));

		// Scrollable views report a small desired height so they don't
		// inflate their parent. The parent layout (Grid star row, Fill
		// alignment, etc.) drives the actual size via PlatformArrange.
		return new Size(width, Math.Max(1, Math.Min(50, heightConstraint)));
	}

	public override void PlatformArrange(Rect rect)
	{
		var platformView = PlatformView;
		if (platformView == null) return;

		if (platformView.GetParent() is Platform.GtkLayoutPanel layoutPanel)
		{
			layoutPanel.SetChildBounds(platformView, rect.X, rect.Y, (int)rect.Width, (int)rect.Height);
		}
	}

	void HookSelectionChanged()
	{
		if (_selectionModel == null)
			return;

		_selectionModel.OnSelectionChanged += OnSelectionChanged;
	}

	void UnhookSelectionChanged()
	{
		if (_selectionModel == null)
			return;

		_selectionModel.OnSelectionChanged -= OnSelectionChanged;
	}

	void OnSelectionChanged(Gtk.SelectionModel sender, Gtk.SelectionModel.SelectionChangedSignalArgs args)
	{
		if (_updatingSelection || VirtualView is not CollectionView collectionView)
			return;

		try
		{
			_updatingSelection = true;
			switch (collectionView.SelectionMode)
			{
				case SelectionMode.None:
					collectionView.SelectedItem = null;
					collectionView.SelectedItems = [];
					break;
				case SelectionMode.Single:
					if (_selectionModel is Gtk.SingleSelection single)
					{
						var idx = (int)single.GetSelected();
						collectionView.SelectedItem = DataItemAt(idx);
						collectionView.SelectedItems = collectionView.SelectedItem != null
							? [collectionView.SelectedItem]
							: [];
					}
					break;
				case SelectionMode.Multiple:
					if (_selectionModel is Gtk.MultiSelection multi)
					{
						var selected = new List<object>();
						var set = multi.GetSelection();
						var count = (uint)set.GetSize();
						for (uint i = 0; i < count; i++)
						{
							var idx = (int)set.GetNth(i);
							if (DataItemAt(idx) is { } selectedItem)
								selected.Add(selectedItem);
						}

						collectionView.SelectedItems = selected;
						collectionView.SelectedItem = selected.Count > 0 ? selected[0] : null;
					}
					break;
			}
		}
		finally
		{
			_updatingSelection = false;
		}
	}

	public static void MapItemsSource(CollectionViewHandler handler, IView view)
	{
		if (view is not CollectionView collectionView)
			return;

		if (!handler._hasMappedSource || !ReferenceEquals(handler._mappedSource, collectionView.ItemsSource))
		{
			handler._collectionEpoch++;
			handler._hasMappedSource = true;
			handler._mappedSource = collectionView.ItemsSource;
			handler._collectionChange = null;
			handler._pendingScrollTo = null;
		}
		handler._remainingItemsThresholdReached = false;
		if (!handler._remainingItemsSourceChanged)
		{
			handler._remainingItemsSourceHorizontalOffset = handler._horizontalAdjustment?.GetValue() ?? 0;
			handler._remainingItemsSourceVerticalOffset = handler._verticalAdjustment?.GetValue() ?? 0;
			handler._remainingItemsScrollPending = false;
		}
		handler._remainingItemsSourceChanged = true;
		handler._viewportObserver?.Invalidate();
		handler._dataRows.Clear();
		if (collectionView.ItemsSource != null)
		{
			if (collectionView.IsGrouped)
			{
				foreach (var group in collectionView.ItemsSource)
				{
					handler._dataRows.Add((group, true, group?.ToString() ?? "Group"));
					if (group is IEnumerable groupItems)
					{
						foreach (var item in groupItems)
							handler._dataRows.Add((item, false, item?.ToString() ?? string.Empty));
					}
				}
			}
			else
			{
				foreach (var item in collectionView.ItemsSource)
					handler._dataRows.Add((item, false, item?.ToString() ?? string.Empty));
			}
		}

		handler.PopulateRows(collectionView);
		if (!ReferenceEquals(((IElementHandler)handler).VirtualView, collectionView))
			return;

		var observed = collectionView.ItemsSource as INotifyCollectionChanged;
		if (!ReferenceEquals(observed, handler._observedCollection))
		{
			handler.UnhookCollectionChanged();
			handler._observedCollection = observed;
			if (observed != null)
				observed.CollectionChanged += handler.OnCollectionChanged;
		}
		handler.ObserveGroups();
	}

	void PopulateRows(CollectionView collectionView)
	{
		// The change can rebind rows, so an earlier unsized observation no longer applies.
		_scrollUpdateUnsizedIndex = _scrollRequestUnsizedIndex = -1;
		bool incremental = _collectionChange is { Action: not NotifyCollectionChangedAction.Reset } &&
			_model != null && _selectionModel != null;
		var oldRows = incremental ? SnapshotRows() : [];
		if (incremental)
			CaptureScrollUpdate(collectionView);
		else
		{
			CancelScrollUpdate();
			_modelResetPending = true;
		}
		if (collectionView.ItemsLayout is GridItemsLayout grid)
			ConfigureGrid(grid);
		_items.Clear();
		_groupHeaderIndices.Clear();
		_headerRowCount = 0;
		_specialRowState = GetSpecialRowState(collectionView);
		UpdateSpecialView(collectionView, HeaderRow);
		UpdateSpecialView(collectionView, FooterRow);
		UpdateSpecialView(collectionView, EmptyRow);

		// Collect all string representations first, then create StringList in one shot
		var strings = new List<string>();

		if (HasContent(collectionView.Header, collectionView.HeaderTemplate))
		{
			_items.Add(HeaderRow);
			strings.Add(string.Empty);
			_headerRowCount = 1;
		}

		foreach (var (item, isGroupHeader, text) in _dataRows)
		{
			if (isGroupHeader)
				_groupHeaderIndices.Add(_items.Count);
			_items.Add(item);
			strings.Add(text);
		}

		if (_dataRows.Count == 0 && HasContent(collectionView.EmptyView, collectionView.EmptyViewTemplate))
		{
			_items.Add(EmptyRow);
			strings.Add(collectionView.EmptyView is View ? string.Empty : collectionView.EmptyView?.ToString() ?? string.Empty);
		}

		if (HasContent(collectionView.Footer, collectionView.FooterTemplate))
		{
			_items.Add(FooterRow);
			strings.Add(string.Empty);
		}

		_rowTexts.Clear();
		_rowTexts.AddRange(strings);
		if (incremental)
		{
			_updatingSelection = true;
			try
			{
				if (!ApplyModelChange(collectionView, oldRows, SnapshotRows()))
					return;
			}
			finally
			{
				_updatingSelection = false;
			}
			_viewportObserver?.Invalidate();
		}
		else
		{
			var previousModel = _model;
			var previousSelection = _selectionModel;
			UnhookSelectionChanged();
			_model = Gtk.StringList.New(strings.ToArray());
			_selectionModel = CreateSelectionModel(collectionView.SelectionMode, _model);
			SetItemsModel(_selectionModel);
			// Retire managed owners only after GTK has switched away from the models.
			(previousSelection as IDisposable)?.Dispose();
			previousModel?.Dispose();
			HookSelectionChanged();
		}

		IssueScrollRequest();
		MapSelectedItem(this, collectionView);
	}

	Row[] SnapshotRows() => _items.Select((item, index) =>
		new Row(item, _groupHeaderIndices.Contains(index), _rowTexts[index])).ToArray();

	void InstallRows(IEnumerable<Row> rows)
	{
		_items.Clear();
		_rowTexts.Clear();
		_groupHeaderIndices.Clear();
		foreach (var row in rows)
		{
			if (row.IsGroupHeader)
				_groupHeaderIndices.Add(_items.Count);
			_items.Add(row.Item);
			_rowTexts.Add(row.Text);
		}
	}

	static bool SameItem(object? first, object? second) => ReferenceEquals(first, second) ||
		(first?.GetType().IsValueType == true && Equals(first, second));

	static bool SameRow(Row first, Row second) => SameItem(first.Item, second.Item) &&
		first.IsGroupHeader == second.IsGroupHeader && first.Text == second.Text;

	(int Start, int Count)? ChangedRows(CollectionView collection, Row[] rows, int index, int count)
	{
		if (index < 0 || count < 0)
			return null;
		int start;
		if (collection.IsGrouped && ReferenceEquals(_collectionSender, _observedCollection))
		{
			var headers = rows.Select((row, position) => (row, position))
				.Where(pair => pair.row.IsGroupHeader).Select(pair => pair.position).ToList();
			if (index + count > headers.Count)
				return null;
			int end = rows.Length > 0 && ReferenceEquals(rows[^1].Item, FooterRow) ? rows.Length - 1 : rows.Length;
			start = index < headers.Count ? headers[index] : _headerRowCount + _dataRows.Count;
			int stop = index + count < headers.Count ? headers[index + count] : end;
			return (start, count == 0 ? 0 : stop - start);
		}
		if (collection.IsGrouped)
		{
			int group = Array.FindIndex(rows, row => row.IsGroupHeader && ReferenceEquals(row.Item, _collectionSender));
			if (group < 0)
				return null;
			start = group + 1 + index;
		}
		else
			start = _headerRowCount + index;
		return start + count <= rows.Length ? (start, count) : null;
	}

	bool ApplyModelChange(CollectionView collection, Row[] before, Row[] after)
	{
		var model = _model!;
		int epoch = _collectionEpoch;
		bool IsCurrent() => epoch == _collectionEpoch && ReferenceEquals(_model, model) &&
			ReferenceEquals(((IElementHandler)this).VirtualView, collection);
		if (_collectionChange is { Action: NotifyCollectionChangedAction.Move, OldItems: { } moved } move &&
			ChangedRows(collection, before, move.OldStartingIndex, moved.Count) is { } from &&
			ChangedRows(collection, after, move.NewStartingIndex, moved.Count) is { } to && from.Count == to.Count)
		{
			var reordered = before.ToList();
			var block = reordered.GetRange(from.Start, from.Count);
			reordered.RemoveRange(from.Start, from.Count);
			if (to.Start <= reordered.Count)
			{
				reordered.InsertRange(to.Start, block);
				if (reordered.Count == after.Length && reordered.Zip(after).All(pair => SameRow(pair.First, pair.Second)))
				{
					if (from.Start != to.Start)
					{
						reordered.RemoveRange(to.Start, block.Count);
						InstallRows(reordered);
						model.Splice((uint)from.Start, (uint)from.Count, []);
						if (!IsCurrent())
							return false;
						InstallRows(after);
						model.Splice((uint)to.Start, 0, block.Select(row => row.Text).ToArray());
					}
					return IsCurrent();
				}
			}
		}

		var replacement = _collectionChange is { Action: NotifyCollectionChangedAction.Replace, OldItems: { } replaced } change
			? ChangedRows(collection, before, change.OldStartingIndex, replaced.Count) : null;
		int prefix = 0;
		while (prefix < before.Length && prefix < after.Length && SameRow(before[prefix], after[prefix]) &&
			!(replacement is { } prefixRange && prefix >= prefixRange.Start && prefix < prefixRange.Start + prefixRange.Count))
			prefix++;
		int suffix = 0;
		while (suffix < before.Length - prefix && suffix < after.Length - prefix &&
			SameRow(before[^(suffix + 1)], after[^(suffix + 1)]) &&
			!(replacement is { } suffixRange && before.Length - suffix - 1 >= suffixRange.Start &&
				before.Length - suffix - 1 < suffixRange.Start + suffixRange.Count))
			suffix++;
		int removed = before.Length - prefix - suffix;
		var added = after.Skip(prefix).Take(after.Length - prefix - suffix).Select(row => row.Text).ToArray();
		if (removed != 0 || added.Length != 0)
			model.Splice((uint)prefix, (uint)removed, added);
		return IsCurrent();
	}

	static Gtk.SelectionModel CreateSelectionModel(SelectionMode mode, Gtk.StringList model)
	{
		switch (mode)
		{
			case SelectionMode.Single:
				// GTK selects the first row by default, which would select the header or a data
				// item the app never selected.
				var single = Gtk.SingleSelection.New(model);
				single.SetAutoselect(false);
				single.SetCanUnselect(true);
				return single;
			case SelectionMode.Multiple:
				return Gtk.MultiSelection.New(model);
			default:
				return Gtk.NoSelection.New(model);
		}
	}

	void UnhookCollectionChanged()
	{
		if (_observedCollection != null)
		{
			_observedCollection.CollectionChanged -= OnCollectionChanged;
			_observedCollection = null;
		}
		foreach (var group in _observedGroups)
			group.CollectionChanged -= OnCollectionChanged;
		_observedGroups.Clear();
	}

	void ObserveGroups()
	{
		var current = _dataRows.Where(row => row.IsGroupHeader).Select(row => row.Item)
			.OfType<INotifyCollectionChanged>().ToHashSet<INotifyCollectionChanged>(ReferenceEqualityComparer.Instance);
		foreach (var group in _observedGroups.Where(group => !current.Contains(group)).ToArray())
		{
			group.CollectionChanged -= OnCollectionChanged;
			_observedGroups.Remove(group);
		}
		foreach (var group in current)
			if (_observedGroups.Add(group))
				group.CollectionChanged += OnCollectionChanged;
	}

	void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
	{
		int epoch = _collectionEpoch;
		if (_uiThread.IsCurrent)
			ProcessCollectionChange(sender, e, epoch);
		else
			_uiThread.Post(() => ProcessCollectionChange(sender, e, epoch));
	}

	void ProcessCollectionChange(object? sender, NotifyCollectionChangedEventArgs change, int epoch)
	{
		_collectionChanges.Enqueue((sender, change, epoch));
		if (_applyingCollectionChange)
			return;
		_applyingCollectionChange = true;
		try
		{
			while (_collectionChanges.TryDequeue(out var pending))
				if (pending.Epoch == _collectionEpoch && VirtualView is CollectionView collection &&
					(ReferenceEquals(pending.Sender, _observedCollection) ||
						pending.Sender is INotifyCollectionChanged group && _observedGroups.Contains(group)))
				{
					_collectionChange = pending.Change;
					_collectionSender = pending.Sender;
					MapItemsSource(this, collection);
				}
		}
		finally
		{
			_collectionChange = null;
			_collectionSender = null;
			_applyingCollectionChange = false;
		}
	}

	public static void MapSelectionMode(CollectionViewHandler handler, IView view)
	{
		if (view is not CollectionView collectionView || handler._model == null || handler.ItemsWidget == null)
			return;

		var previousSelection = handler._selectionModel;
		handler.UnhookSelectionChanged();
		handler._selectionModel = CreateSelectionModel(collectionView.SelectionMode, handler._model);
		handler.SetItemsModel(handler._selectionModel);
		(previousSelection as IDisposable)?.Dispose();
		handler.HookSelectionChanged();
		MapSelectedItem(handler, view);
	}

	public static void MapSelectedItem(CollectionViewHandler handler, IView view)
	{
		if (view is not CollectionView collectionView || handler._selectionModel == null)
			return;

		try
		{
			handler._updatingSelection = true;
			if (collectionView.SelectionMode == SelectionMode.None)
			{
				handler._selectionModel.UnselectAll();
				return;
			}

			if (collectionView.SelectionMode == SelectionMode.Single && handler._selectionModel is Gtk.SingleSelection single)
			{
				var selectedIndex = collectionView.SelectedItem != null
					? handler._items.IndexOf(collectionView.SelectedItem)
					: -1;
				single.SetSelected(selectedIndex >= 0 ? (uint)selectedIndex : uint.MaxValue);
			}

			if (collectionView.SelectionMode == SelectionMode.Multiple && handler._selectionModel is Gtk.MultiSelection multi)
			{
				multi.UnselectAll();
				var selectedItems = collectionView.SelectedItems;
				if (selectedItems == null)
					return;

				foreach (var selected in selectedItems)
				{
					var idx = handler._items.IndexOf(selected);
					if (idx >= 0)
						multi.SelectItem((uint)idx, false);
				}
			}
		}
		finally
		{
			handler._updatingSelection = false;
		}
	}

	public static void MapSelectedItems(CollectionViewHandler handler, IView view)
	{
		MapSelectedItem(handler, view);
	}

	public static void MapEmptyView(CollectionViewHandler handler, IView view)
	{
		if (view is not CollectionView collectionView)
			return;
		handler.ReloadRows(collectionView);
	}

	public static void MapScrollBarVisibility(CollectionViewHandler handler, IView view)
	{
		if (view is not CollectionView collectionView || handler.PlatformView == null)
			return;

		var h = collectionView.HorizontalScrollBarVisibility switch
		{
			ScrollBarVisibility.Always => Gtk.PolicyType.Always,
			ScrollBarVisibility.Never => Gtk.PolicyType.Never,
			_ => Gtk.PolicyType.Automatic,
		};
		var v = collectionView.VerticalScrollBarVisibility switch
		{
			ScrollBarVisibility.Always => Gtk.PolicyType.Always,
			ScrollBarVisibility.Never => Gtk.PolicyType.Never,
			_ => Gtk.PolicyType.Automatic,
		};
		handler.PlatformView.SetPolicy(h, v);
	}

	public static void MapHeader(CollectionViewHandler handler, IView view)
	{
		if (view is not CollectionView collectionView)
			return;
		handler.ReloadRows(collectionView);
	}

	public static void MapFooter(CollectionViewHandler handler, IView view)
	{
		if (view is not CollectionView collectionView)
			return;
		handler.ReloadRows(collectionView);
	}

	public static void MapItemsLayout(CollectionViewHandler handler, IView view)
	{
		if (view is not CollectionView collectionView || handler.ItemsWidget == null)
			return;

		var observedLayout = collectionView.ItemsLayout as GridItemsLayout;
		if (!ReferenceEquals(handler._observedLayout, observedLayout))
		{
			if (handler._observedLayout != null)
				handler._observedLayout.PropertyChanged -= handler.OnItemsLayoutChanged;
			handler._observedLayout = observedLayout;
			if (handler._observedLayout != null)
				handler._observedLayout.PropertyChanged += handler.OnItemsLayoutChanged;
		}
		if ((collectionView.ItemsLayout is GridItemsLayout) != (handler._gridView != null))
		{
			handler.RebuildListView();
			MapAccessibility(handler, view);
		}
		if (collectionView.ItemsLayout is GridItemsLayout grid)
		{
			handler.ConfigureGrid(grid);
			return;
		}

		var orientation = handler.IsHorizontal ? Gtk.Orientation.Horizontal : Gtk.Orientation.Vertical;
		if (handler._listView!.GetOrientation() != orientation)
		{
			handler._listView.SetOrientation(orientation);
			foreach (var entry in handler._realizedViews.Values.ToArray())
				handler.SizeRowView(entry.View);
			foreach (var (row, entry) in handler._specialViews.Where(pair => pair.Value.Item != null))
			{
				if (row == EmptyRow)
					handler.BindSpecialRow(collectionView, row, entry.Item!);
				else
					handler.SizeRowView(entry.View);
			}
			handler.OnViewportAllocated(handler.PlatformView.GetAllocatedWidth(), handler.PlatformView.GetAllocatedHeight());
		}
	}

	void OnItemsLayoutChanged(object? sender, PropertyChangedEventArgs args)
	{
		if (args.PropertyName == nameof(GridItemsLayout.Span) && VirtualView is CollectionView collectionView)
			MapItemsLayout(this, collectionView);
	}

	public static void MapBackgroundColor(CollectionViewHandler handler, IView view)
	{
		ViewMapper.UpdateProperty(handler, view, nameof(IView.Background));
	}

	public static void MapItemTemplate(CollectionViewHandler handler, IView view)
	{
		// Rebuild the items view with the appropriate factory (string vs template).
		handler.RebuildListView();
		MapItemsLayout(handler, view);
		MapAccessibility(handler, view);
	}

	public static void MapItemSizingStrategy(CollectionViewHandler handler, IView view) { }
	public static void MapItemsUpdatingScrollMode(CollectionViewHandler handler, IView view) =>
		handler.CancelScrollUpdate();
	public static void MapIsGrouped(CollectionViewHandler handler, IView view)
	{
		// Grouping affects how ItemsSource is flattened — re-map items
		MapItemsSource(handler, view);
	}
	public static void MapCanReorderItems(CollectionViewHandler handler, IView view) { }
	public static void MapAccessibility(CollectionViewHandler handler, IView view)
	{
		if (handler.PlatformView is null || handler.ItemsWidget is null || view is not BindableObject bindable)
			return;

		var excluded = AutomationProperties.GetExcludedWithChildren(bindable);
		var inAccessibleTree = AutomationProperties.GetIsInAccessibleTree(bindable);
		var role = excluded == true || inAccessibleTree == false
			? Gtk.AccessibleRole.None
			: handler._gridView != null ? Gtk.AccessibleRole.Grid : Gtk.AccessibleRole.List;

		if (view is CollectionView collectionView)
		{
			var description = SemanticProperties.GetDescription(collectionView);
			var hint = SemanticProperties.GetHint(collectionView);
			var isHeading = SemanticProperties.GetHeadingLevel(collectionView) != SemanticHeadingLevel.None;
			foreach (var widget in new Gtk.Widget[] { handler.PlatformView, handler.ItemsWidget })
			{
				widget.SetAccessibleText(Gtk.AccessibleProperty.Description, description);
				widget.SetAccessibleText(Gtk.AccessibleProperty.HelpText, hint);
				widget.SetHeading(false);
				widget.AccessibleRole = role == Gtk.AccessibleRole.None
					? role
					: isHeading ? Gtk.AccessibleRole.Heading : role;
			}
		}
	}
}
