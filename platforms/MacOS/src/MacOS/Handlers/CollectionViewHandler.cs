using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using CoreGraphics;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Handlers;
using AppKit;
using Foundation;
using ObjCRuntime;

using Microsoft.Maui.Platforms.MacOS.Platform;

namespace Microsoft.Maui.Platforms.MacOS.Handlers;

public partial class CollectionViewHandler : MacOSViewHandler<CollectionView, NSScrollView>
{
    public static readonly IPropertyMapper<CollectionView, CollectionViewHandler> Mapper =
        new PropertyMapper<CollectionView, CollectionViewHandler>(ViewMapper)
        {
            [nameof(ItemsView.ItemsSource)] = MapItemsSource,
            [nameof(ItemsView.ItemTemplate)] = MapItemTemplate,
            [nameof(ItemsView.EmptyView)] = MapEmptyView,
            [nameof(ItemsView.EmptyViewTemplate)] = MapEmptyView,
            [nameof(StructuredItemsView.ItemsLayout)] = MapItemsLayout,
            [nameof(StructuredItemsView.Header)] = MapHeaderFooter,
            [nameof(StructuredItemsView.Footer)] = MapHeaderFooter,
            [nameof(StructuredItemsView.HeaderTemplate)] = MapHeaderFooter,
            [nameof(StructuredItemsView.FooterTemplate)] = MapHeaderFooter,
            [nameof(SelectableItemsView.SelectionMode)] = MapSelectionMode,
            [nameof(SelectableItemsView.SelectedItem)] = MapSelectedItem,
            [nameof(SelectableItemsView.SelectedItems)] = MapSelectedItems,
            [nameof(GroupableItemsView.IsGrouped)] = MapIsGrouped,
            [nameof(GroupableItemsView.GroupHeaderTemplate)] = MapGroupHeaderTemplate,
            [nameof(GroupableItemsView.GroupFooterTemplate)] = MapGroupFooterTemplate,
        };

    public static readonly CommandMapper<CollectionView, CollectionViewHandler> CvCommandMapper =
        new(ViewCommandMapper)
        {
            [nameof(ItemsView.ScrollTo)] = MapScrollTo,
        };

    FlippedDocumentView? _documentView;
    MacOSContainerView? _itemsContainer;
    INotifyCollectionChanged? _observableSource;
    NSObject? _scrollObserver;
    INotifyPropertyChanged? _itemsLayoutNotifier;
    ItemsView? _subscribedScrollToSource;
    SelectableItemsView? _subscribedSelectionSource;

    // Virtualization state
    readonly List<ItemInfo> _flatItems = new();
    readonly Dictionary<int, (IView mauiView, NSView platformView)> _visibleViews = new();
    readonly Dictionary<VisualElement, int> _realizedIndices = new();
    readonly Dictionary<DataTemplate, Queue<IView>> _recyclePool = new();
    // App-owned Header/Footer views and the handler this CollectionView created for each and keeps for reuse.
    readonly Dictionary<IView, IElementHandler> _realizedDirectViews = new(ReferenceEqualityComparer.Instance);
    nfloat _estimatedItemHeight = 44;
    bool _positionsCalculated;
    readonly HashSet<int> _selectedIndices = new();
    readonly ConditionalWeakTable<VisualElement, StrongBox<bool>> _shownSelected = new();
    int? _lastUserSelectedIndex;
    bool _isUpdatingSelection;
    bool _isMeasuringItem;
    bool _relayoutScheduled;
    int _disconnectGeneration;

    // VisualElement.IsItemSelected is internal (MAUI 10.0.110+ and 11). It drives the Selected visual state
    // exactly as MAUI's iOS/Android cells do. Older MAUI 10 releases lack it, so probe once and fall back.
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "get_IsItemSelected")]
    static extern bool GetIsItemSelected(VisualElement element);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_IsItemSelected")]
    static extern void SetIsItemSelected(VisualElement element, bool value);

    static bool? s_isItemSelectedSupported;

    static bool IsItemSelectedSupported(VisualElement element)
    {
        if (s_isItemSelectedSupported is bool supported)
            return supported;

        try
        {
            _ = GetIsItemSelected(element);
            s_isItemSelectedSupported = true;
        }
        catch (MissingMethodException)
        {
            s_isItemSelectedSupported = false;
        }

        return s_isItemSelectedSupported.Value;
    }

    // Header/Footer/EmptyView
    NSView? _emptyView;
    IView? _emptyMauiView;
    bool _remainingThresholdFired;
    bool _isInLayout;
    bool _isReloading;
    nfloat _lastMeasurementConstraint = -1;
    bool _lastMeasurementWasHorizontal;
    bool _measureContent;
    bool _measureContentWasHorizontal;
    nfloat _reportedContentExtent = -1;
    nfloat _correctedArrangedExtent = -1;
    bool _contentMeasureInvalidationPending;
    int _contentMeasureInvalidationGeneration;

    // Threshold: render items this far beyond the visible rect
    static readonly nfloat OverScanPixels = 200;

    public CollectionViewHandler() : base(Mapper, CvCommandMapper)
    {
    }

    protected override NSScrollView CreatePlatformView()
    {
        var scrollView = new NSScrollView
        {
            HasVerticalScroller = true,
            HasHorizontalScroller = true,
            AutohidesScrollers = true,
            DrawsBackground = false,
        };

        _documentView = new FlippedDocumentView();
        _itemsContainer = new MacOSContainerView();
        _documentView.AddSubview(_itemsContainer);
        scrollView.DocumentView = _documentView;

        return scrollView;
    }

    public override void SetVirtualView(IView view)
    {
        var previousVirtualView = ((IElementHandler)this).VirtualView;
        if (!ReferenceEquals(previousVirtualView, view) && previousVirtualView != null)
        {
            _disconnectGeneration++;
            _relayoutScheduled = false;
            _measureContent = false;
            _reportedContentExtent = -1;
            _correctedArrangedExtent = -1;
            ClearRealizedAndPooledViews();
            RemoveEmptyView();
            _flatItems.Clear();
            _selectedIndices.Clear();
            _lastUserSelectedIndex = null;
            _positionsCalculated = false;
            _remainingThresholdFired = false;
        }

        base.SetVirtualView(view);

        var currentVirtualView = ((IElementHandler)this).VirtualView;
        if (!ReferenceEquals(previousVirtualView, currentVirtualView))
            SubscribeVirtualViewEvents(currentVirtualView);
    }

    protected override void ConnectHandler(NSScrollView platformView)
    {
        base.ConnectHandler(platformView);
        SubscribeScroll();
        SubscribeVirtualViewEvents(((IElementHandler)this).VirtualView);
    }

    protected override void DisconnectHandler(NSScrollView platformView)
    {
        _disconnectGeneration++;
        _relayoutScheduled = false;
        _measureContent = false;
        _reportedContentExtent = -1;
        _correctedArrangedExtent = -1;
        UnsubscribeScroll();
        UnsubscribeCollection();
        SubscribeVirtualViewEvents(null);

        ClearRealizedAndPooledViews();
        RemoveEmptyView();
        _flatItems.Clear();
        _selectedIndices.Clear();
        _lastUserSelectedIndex = null;
        _positionsCalculated = false;
        _remainingThresholdFired = false;

        base.DisconnectHandler(platformView);
    }

    void SubscribeVirtualViewEvents(object? virtualView)
    {
        if (!ReferenceEquals(_subscribedScrollToSource, virtualView))
        {
            if (_subscribedScrollToSource != null)
            {
                _subscribedScrollToSource.ScrollToRequested -= OnScrollToRequested;
                _subscribedScrollToSource = null;
            }

            if (virtualView is ItemsView itemsView)
            {
                _subscribedScrollToSource = itemsView;
                _subscribedScrollToSource.ScrollToRequested += OnScrollToRequested;
            }
        }

        if (!ReferenceEquals(_subscribedSelectionSource, virtualView))
        {
            if (_subscribedSelectionSource != null)
            {
                _subscribedSelectionSource.SelectionChanged -= OnVirtualSelectionChanged;
                _subscribedSelectionSource = null;
            }

            if (virtualView is SelectableItemsView selectable)
            {
                _subscribedSelectionSource = selectable;
                _subscribedSelectionSource.SelectionChanged += OnVirtualSelectionChanged;
            }
        }

        SubscribeItemsLayout((virtualView as StructuredItemsView)?.ItemsLayout);
    }

    void ClearRealizedAndPooledViews(bool keepDirectViewHandlers = false)
    {
        var parent = ((IElementHandler)this).VirtualView as Element;
        foreach (var kvp in _visibleViews)
        {
            var isDirectView = _realizedDirectViews.ContainsKey(kvp.Value.mauiView);
            DetachView(kvp.Value.mauiView, kvp.Value.platformView, parent, disconnectHandler: !isDirectView);
        }
        _visibleViews.Clear();
        _realizedIndices.Clear();

        if (!keepDirectViewHandlers)
        {
            foreach (var (directView, retained) in _realizedDirectViews)
                ReleaseDirectView(directView, retained);
            _realizedDirectViews.Clear();
        }

        foreach (var pool in _recyclePool.Values)
        {
            while (pool.Count > 0)
            {
                var pooled = pool.Dequeue();
                if (pooled is VisualElement ve)
                {
                    ve.MeasureInvalidated -= OnItemMeasureInvalidated;
                    ve.PropertyChanged -= OnItemPropertyChanged;
                    _shownSelected.Remove(ve);
                }
                if (pooled is Element elem && parent != null && elem.Parent == parent)
                    parent.RemoveLogicalChild(elem);
                pooled.DisconnectHandlers();
            }
        }
        _recyclePool.Clear();
    }

    void DetachView(IView mauiView, NSView platformView, Element? parent, bool disconnectHandler)
    {
        if (mauiView is VisualElement ve)
        {
            ve.MeasureInvalidated -= OnItemMeasureInvalidated;
            ve.PropertyChanged -= OnItemPropertyChanged;
            _realizedIndices.Remove(ve);
        }

        platformView.RemoveFromSuperview();
        if (mauiView is Element elem && parent != null && elem.Parent == parent)
            parent.RemoveLogicalChild(elem);

        // Template-created views get new handlers when realized again, so release their whole tree.
        if (disconnectHandler)
            mauiView.DisconnectHandlers();
    }

    // Release the handler this CollectionView created for an app-owned Header/Footer view. If the view has
    // since been hosted elsewhere, only the retained handler is released, never the other host's.
    static void ReleaseDirectView(IView view, IElementHandler retained)
    {
        if (ReferenceEquals(view.Handler, retained))
            view.DisconnectHandlers();
        else
            retained.DisconnectHandler();
    }

    void OnVirtualSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_isUpdatingSelection)
            SyncSelectionFromVirtualView();
    }

    void OnScrollToRequested(object? sender, ScrollToRequestEventArgs args)
        => HandleScrollTo(args);

    public override Size GetDesiredSize(double widthConstraint, double heightConstraint)
    {
        var size = base.GetDesiredSize(widthConstraint, heightConstraint);
        var isHorizontal = GetOrientation(VirtualView.ItemsLayout) == ItemsLayoutOrientation.Horizontal;
        var view = (IView)VirtualView;
        var explicitSize = isHorizontal ? view.Width : view.Height;
        var measureContent = double.IsPositiveInfinity(isHorizontal ? widthConstraint : heightConstraint)
            && !(double.IsFinite(explicitSize) && explicitSize >= 0);
        // Sticky across finite probes so they cannot stop arrange-time row
        // resizes from re-invalidating a parent that sizes us to content;
        // ShouldInvalidateContentMeasure re-checks orientation/explicit size.
        if (measureContent)
        {
            _measureContent = true;
            _measureContentWasHorizontal = isHorizontal;
        }
        if (!measureContent || _flatItems.Count == 0 || _itemsContainer == null)
            return size;

        // NSScrollView has no intrinsic content size. In a parent ScrollView,
        // report our document extent instead of its zero native fitting size.
        // Predict the cross-axis size the parent will arrange us at (mirroring
        // LayoutExtensions.ComputeFrame) and keep measure read-only, so measure
        // probes never evict the row measurements that arrange relies on.
        var cross = isHorizontal
            ? ResolveCrossAxis(heightConstraint, view.Height, view.MaximumHeight, view.Margin.VerticalThickness,
                view.VerticalLayoutAlignment, size.Height)
            : ResolveCrossAxis(widthConstraint, view.Width, view.MaximumWidth, view.Margin.HorizontalThickness,
                view.HorizontalLayoutAlignment, size.Width);
        // An unknown (≤0) cross size, e.g. non-Fill or an unbounded cross axis,
        // keeps the pre-existing native size; see known limitations in #698.
        if (!(cross > 0))
            return size;
        var contentExtent = ComputeContentExtent(cross, isHorizontal);
        // Keep the last content report across finite probes; corrections are
        // deduplicated per reported/arranged pair, so a stale report cannot loop.
        if (Math.Abs((double)(contentExtent - _reportedContentExtent)) > 1)
            _correctedArrangedExtent = -1;
        _reportedContentExtent = contentExtent;
        var extent = (double)contentExtent;
        var minimum = isHorizontal ? view.MinimumWidth : view.MinimumHeight;
        var maximum = isHorizontal ? view.MaximumWidth : view.MaximumHeight;
        extent = Math.Max(extent, double.IsFinite(minimum) && minimum >= 0 ? minimum : 0);
        if (double.IsFinite(maximum) && maximum >= 0)
            extent = Math.Min(extent, maximum);
        return isHorizontal ? new Size(extent, size.Height) : new Size(size.Width, extent);
    }

    // ComputeFrame arranges Fill views without an explicit size at
    // min(bounds, Maximum) - margin, where bounds = constraint + margin;
    // every other view is arranged at its desired (base-measured) size.
    static double ResolveCrossAxis(double constraint, double explicitSize, double maximum, double margin,
        Microsoft.Maui.Primitives.LayoutAlignment alignment, double desired)
    {
        if (alignment != Microsoft.Maui.Primitives.LayoutAlignment.Fill || (double.IsFinite(explicitSize) && explicitSize >= 0) ||
            !double.IsFinite(constraint))
            return desired;
        return Math.Max(0, Math.Min(constraint + margin, maximum) - margin);
    }

    // Read-only prediction of the scroll-axis extent. Row sizes measured at the
    // last arranged width serve as estimates for any probe width: arrange
    // re-measures rows at the real width and re-invalidates if they change, so
    // measure probes neither evict the cache nor settle on generic estimates.
    nfloat ComputeContentExtent(double cross, bool isHorizontal)
    {
        var saved = new (nfloat Position, nfloat Size, int Cross)[_flatItems.Count];
        for (var i = 0; i < saved.Length; i++)
        {
            var info = _flatItems[i];
            saved[i] = (info.Position, info.Size, info.CrossPosition);
        }

        var positionsCalculated = _positionsCalculated;
        try
        {
            var rect = isHorizontal ? new Rect(0, 0, 0, cross) : new Rect(0, 0, cross, 0);
            CalculateItemPositions(rect, isHorizontal);
            return _flatItems.Max(info => info.Position + info.Size);
        }
        finally
        {
            for (var i = 0; i < saved.Length; i++)
            {
                var info = _flatItems[i];
                (info.Position, info.Size, info.CrossPosition) = saved[i];
            }
            _positionsCalculated = positionsCalculated;
        }
    }

    public override void PlatformArrange(Rect rect)
    {
        base.PlatformArrange(rect);
        if (rect.Width > 0 && rect.Height > 0 && !_isInLayout)
        {
            _isInLayout = true;
            try
            {
                InvalidateMeasurementsForConstraintChange(rect);
                CalculatePositions(rect);
                UpdateVisibleItems(rect);
                // Arrange may reset rows to estimates after a width change
                // without any row differing from its estimate; re-measure the
                // parent whenever the arranged extent differs from the one
                // last reported, so the slot always matches the document.
                // At most one correction per reported/arranged pair, so a parent
                // that only re-measures with finite probes cannot loop.
                if (_reportedContentExtent >= 0 && _flatItems.Count > 0)
                {
                    var arrangedExtent = _flatItems.Max(info => info.Position + info.Size);
                    if (Math.Abs((double)(arrangedExtent - _reportedContentExtent)) <= 1)
                        _correctedArrangedExtent = -1;
                    else if (
                        Math.Abs((double)(arrangedExtent - _correctedArrangedExtent)) > 1 &&
                        ShouldInvalidateContentMeasure())
                    {
                        _correctedArrangedExtent = arrangedExtent;
                        InvalidateContentMeasure();
                    }
                }
            }
            finally
            {
                _isInLayout = false;
            }
        }
    }

    #region Scroll Observation

    void SubscribeScroll()
    {
        var clipView = PlatformView.ContentView;
        clipView.PostsBoundsChangedNotifications = true;
        _scrollObserver = NSNotificationCenter.DefaultCenter.AddObserver(
            NSView.BoundsChangedNotification,
            OnScrollChanged,
            clipView);
    }

    void UnsubscribeScroll()
    {
        if (_scrollObserver != null)
        {
            NSNotificationCenter.DefaultCenter.RemoveObserver(_scrollObserver);
            _scrollObserver = null;
        }
    }

    void OnScrollChanged(NSNotification notification)
    {
        UpdateVisibleItems();
        CheckRemainingItemsThreshold();
    }

    #endregion

    #region Virtualization

    record ItemInfo
    {
        public object? DataItem { get; init; }
        public DataTemplate? Template { get; init; }
        public IView? DirectView { get; init; }
        public bool InheritCollectionBindingContext { get; init; }
        public bool IsGroupHeader { get; init; }
        public bool IsGroupFooter { get; init; }
        public bool IsHeader { get; init; }
        public bool IsFooter { get; init; }
        public nfloat Position { get; set; }
        public nfloat Size { get; set; }
        public bool Measured { get; set; }
        public bool HasMeasurement { get; set; }
        public int CrossPosition { get; set; }

        public bool SpansGrid => IsHeader || IsFooter;
    }

    void CalculatePositions(Rect rect)
    {
        if (_flatItems.Count == 0)
        {
            // Ensure document view fills the scroll view for empty state
            if (_documentView != null)
                _documentView.Frame = new CGRect(0, 0, rect.Width, rect.Height);
            if (_itemsContainer != null)
                _itemsContainer.Frame = new CGRect(0, 0, rect.Width, rect.Height);
            UpdateEmptyView(rect);
            return;
        }

        RemoveEmptyView();

        var layout = (VirtualView as StructuredItemsView)?.ItemsLayout;
        var isHorizontal = GetOrientation(layout) == ItemsLayoutOrientation.Horizontal;
        CalculateItemPositions(rect, isHorizontal);

        // Resize document/container
        var totalSize = _flatItems.Count > 0
            ? _flatItems.Max(info => info.Position + info.Size)
            : 0;

        if (isHorizontal)
        {
            _itemsContainer!.Frame = new CGRect(0, 0, totalSize, rect.Height);
            _documentView!.Frame = new CGRect(0, 0, totalSize, rect.Height);
        }
        else
        {
            _itemsContainer!.Frame = new CGRect(0, 0, rect.Width, totalSize);
            _documentView!.Frame = new CGRect(0, 0, rect.Width, totalSize);
        }

        _positionsCalculated = true;
    }

    void CalculateItemPositions(Rect rect, bool isHorizontal)
    {
        var layout = (VirtualView as StructuredItemsView)?.ItemsLayout;
        var span = GetSpan(layout);
        var itemSpacing = (nfloat)GetItemSpacing(layout);
        var lineSpacing = (nfloat)GetLineSpacing(layout);

        if (span > 1)
            CalculateGridPositions(rect, span, itemSpacing, lineSpacing, isHorizontal);
        else
            CalculateLinearPositions(rect, itemSpacing, isHorizontal);
    }

    void CalculateLinearPositions(Rect rect, nfloat spacing, bool isHorizontal)
    {
        nfloat offset = 0;
        foreach (var info in _flatItems)
        {
            info.Position = offset;
            if (!info.HasMeasurement)
                info.Size = _estimatedItemHeight;
            offset += info.Size + spacing;
        }
    }

    void CalculateGridPositions(Rect rect, int span, nfloat hSpacing, nfloat vSpacing, bool isHorizontal)
    {
        if (isHorizontal)
        {
            nfloat x = 0;
            nfloat columnWidth = 0;
            int columnCount = 0;
            for (int i = 0; i < _flatItems.Count; i++)
            {
                var info = _flatItems[i];
                if (info.SpansGrid)
                {
                    if (columnCount > 0)
                    {
                        x += columnWidth + hSpacing;
                        columnWidth = 0;
                        columnCount = 0;
                    }
                    info.Position = x;
                    info.CrossPosition = 0;
                    if (!info.HasMeasurement)
                        info.Size = _estimatedItemHeight;
                    x += info.Size + hSpacing;
                    continue;
                }

                if (columnCount == span)
                {
                    x += columnWidth + hSpacing;
                    columnWidth = 0;
                    columnCount = 0;
                }
                info.Position = x;
                info.CrossPosition = columnCount++;
                if (!info.HasMeasurement)
                    info.Size = _estimatedItemHeight;
                if (info.Size > columnWidth)
                    columnWidth = info.Size;
            }
        }
        else
        {
            var totalHSpacing = hSpacing * (span - 1);
            var colWidth = ((nfloat)rect.Width - totalHSpacing) / span;
            if (colWidth < 20) colWidth = 20;

            nfloat y = 0;
            nfloat rowHeight = 0;
            int rowCount = 0;
            for (int i = 0; i < _flatItems.Count; i++)
            {
                var info = _flatItems[i];
                if (info.SpansGrid)
                {
                    if (rowCount > 0)
                    {
                        y += rowHeight + vSpacing;
                        rowHeight = 0;
                        rowCount = 0;
                    }
                    info.Position = y;
                    info.CrossPosition = 0;
                    if (!info.HasMeasurement)
                        info.Size = _estimatedItemHeight;
                    y += info.Size + vSpacing;
                    continue;
                }

                if (rowCount == span)
                {
                    y += rowHeight + vSpacing;
                    rowHeight = 0;
                    rowCount = 0;
                }
                info.Position = y;
                info.CrossPosition = rowCount++;
                if (!info.HasMeasurement)
                    info.Size = _estimatedItemHeight;
                if (info.Size > rowHeight)
                    rowHeight = info.Size;
            }
        }
    }

    void UpdateVisibleItems() => UpdateVisibleItems(null);

    void UpdateVisibleItems(Rect? viewportOverride)
    {
        if (_itemsContainer == null || _documentView == null || !_positionsCalculated || _flatItems.Count == 0)
            return;

        var visibleRect = PlatformView.ContentView.Bounds;
        var layout = (VirtualView as StructuredItemsView)?.ItemsLayout;
        var isHorizontal = GetOrientation(layout) == ItemsLayoutOrientation.Horizontal;
        var span = GetSpan(layout);

        // During initial layout, ContentView.Bounds may not yet reflect the final size.
        // Use the viewport override (from PlatformArrange rect) if it's larger.
        if (viewportOverride is Rect vp)
        {
            if (isHorizontal && vp.Width > visibleRect.Width)
                visibleRect = new CGRect(visibleRect.X, visibleRect.Y, vp.Width, visibleRect.Height);
            else if (!isHorizontal && vp.Height > visibleRect.Height)
                visibleRect = new CGRect(visibleRect.X, visibleRect.Y, visibleRect.Width, vp.Height);
        }

        nfloat viewStart, viewEnd;
        if (isHorizontal)
        {
            viewStart = (nfloat)visibleRect.X - OverScanPixels;
            viewEnd = (nfloat)(visibleRect.X + visibleRect.Width) + OverScanPixels;
        }
        else
        {
            viewStart = (nfloat)visibleRect.Y - OverScanPixels;
            viewEnd = (nfloat)(visibleRect.Y + visibleRect.Height) + OverScanPixels;
        }

        if (viewStart < 0) viewStart = 0;

        // Find which items should be visible
        var shouldBeVisible = new HashSet<int>();
        for (int i = 0; i < _flatItems.Count; i++)
        {
            var info = _flatItems[i];
            var itemEnd = info.Position + info.Size;
            if (itemEnd >= viewStart && info.Position <= viewEnd)
                shouldBeVisible.Add(i);
        }

        // Remove items that are no longer visible
        var toRemove = new List<int>();
        foreach (var kvp in _visibleViews)
        {
            if (!shouldBeVisible.Contains(kvp.Key))
                toRemove.Add(kvp.Key);
        }
        foreach (var idx in toRemove)
        {
            var (mauiView, platformView) = _visibleViews[idx];
            DetachView(mauiView, platformView, VirtualView as Element, disconnectHandler: false);
            RecycleView(idx, mauiView);
            _visibleViews.Remove(idx);
        }

        // Add items that should be visible but aren't yet
        var containerWidth = (nfloat)_itemsContainer.Frame.Width;
        var containerHeight = (nfloat)_itemsContainer.Frame.Height;
        var itemSpacing = (nfloat)GetItemSpacing(layout);
        var lineSpacing = (nfloat)GetLineSpacing(layout);
        bool needsRecalc = false;

        foreach (var idx in shouldBeVisible)
        {
            var info = _flatItems[idx];
            IView mauiView;
            NSView platformView;
            bool newlyRealized = false;
            if (_visibleViews.TryGetValue(idx, out var visible))
            {
                if (info.Measured && viewportOverride is null)
                    continue;
                (mauiView, platformView) = visible;
            }
            else
            {
                newlyRealized = true;
                (mauiView, platformView) = CreateOrReuseView(idx, info);
                _itemsContainer.AddSubview(platformView);
                _visibleViews[idx] = (mauiView, platformView);
                if (mauiView is Element elem && VirtualView is Element parent && elem.Parent != parent)
                    parent.AddLogicalChild(elem);
                if (mauiView is VisualElement ve)
                {
                    _realizedIndices[ve] = idx;
                    ve.MeasureInvalidated -= OnItemMeasureInvalidated;
                    ve.MeasureInvalidated += OnItemMeasureInvalidated;
                    if (!IsItemSelectedSupported(ve))
                    {
                        ve.PropertyChanged -= OnItemPropertyChanged;
                        ve.PropertyChanged += OnItemPropertyChanged;
                    }
                }
            }

            // Measure and position. A Header/Footer coming back into view may have been rebound while
            // detached (or recreated from its template), so measure it again instead of trusting its old size.
            if (!info.Measured || (newlyRealized && (info.IsHeader || info.IsFooter)))
            {
                var availableWidth = span > 1 && !isHorizontal && !info.SpansGrid
                    ? (containerWidth - itemSpacing * (span - 1)) / span
                    : containerWidth;
                if (availableWidth < 20)
                    availableWidth = 20;
                var availableHeight = span > 1 && isHorizontal && !info.SpansGrid
                    ? (containerHeight - lineSpacing * (span - 1)) / span
                    : containerHeight;
                if (availableHeight < 20)
                    availableHeight = 20;
                nfloat measuredSize;
                _isMeasuringItem = true;
                try
                {
                    measuredSize = isHorizontal
                        ? MeasureItemWidth(platformView, availableHeight)
                        : MeasureItemHeight(platformView, availableWidth);
                }
                finally
                {
                    _isMeasuringItem = false;
                }

                if (Math.Abs(measuredSize - info.Size) > 1)
                {
                    info.Size = measuredSize;
                    info.Measured = true;
                    info.HasMeasurement = true;
                    needsRecalc = true;
                }
                else
                {
                    info.Measured = true;
                    info.HasMeasurement = true;
                }
            }

            PositionItem(platformView, info, idx, isHorizontal, span, containerWidth, containerHeight,
                itemSpacing, lineSpacing);

            if (newlyRealized && !info.IsGroupHeader && !info.IsGroupFooter && !info.IsHeader && !info.IsFooter)
                UpdateSelectionVisual(idx, _selectedIndices.Contains(idx));
        }

        // If any measurements changed, recalculate positions and reposition all visible items,
        // then re-check if more items now fit in the viewport
        if (needsRecalc)
        {
            var rect = new Rect(0, 0, PlatformView.Bounds.Width, PlatformView.Bounds.Height);
            CalculatePositions(rect);
            var updatedWidth = (nfloat)_itemsContainer.Frame.Width;
            var updatedHeight = (nfloat)_itemsContainer.Frame.Height;
            foreach (var kvp in _visibleViews)
            {
                var itemInfo = _flatItems[kvp.Key];
                PositionItem(kvp.Value.platformView, itemInfo, kvp.Key,
                    isHorizontal, span, updatedWidth, updatedHeight,
                    itemSpacing, lineSpacing);
                if (!itemInfo.IsGroupHeader && !itemInfo.IsGroupFooter && !itemInfo.IsHeader && !itemInfo.IsFooter &&
                    _selectedIndices.Contains(kvp.Key))
                {
                    UpdateSelectionVisual(kvp.Key, true);
                }
            }
            // Items shrank — more items may now fit in the viewport; re-run once
            UpdateVisibleItems(viewportOverride);
            if (ShouldInvalidateContentMeasure())
                InvalidateContentMeasure();
        }
    }

    bool ShouldInvalidateContentMeasure()
    {
        if (!_measureContent || VirtualView is not IView view)
            return false;
        var isHorizontal = GetOrientation((VirtualView as StructuredItemsView)?.ItemsLayout) ==
            ItemsLayoutOrientation.Horizontal;
        var explicitSize = isHorizontal ? view.Width : view.Height;
        return isHorizontal == _measureContentWasHorizontal &&
            !(double.IsFinite(explicitSize) && explicitSize >= 0);
    }

    void InvalidateContentMeasure()
    {
        if (_contentMeasureInvalidationPending && _contentMeasureInvalidationGeneration == _disconnectGeneration)
            return;

        if (!_isInLayout)
        {
            ((IView)VirtualView).InvalidateMeasure();
            return;
        }

        _contentMeasureInvalidationPending = true;
        var generation = _contentMeasureInvalidationGeneration = _disconnectGeneration;
        var virtualView = ((IElementHandler)this).VirtualView;
        CoreFoundation.DispatchQueue.MainQueue.DispatchAsync(() =>
        {
            if (generation != _disconnectGeneration)
                return;
            _contentMeasureInvalidationPending = false;
            if (((IElementHandler)this).VirtualView is IView current && ReferenceEquals(current, virtualView))
                current.InvalidateMeasure();
        });
    }

    void OnItemMeasureInvalidated(object? sender, EventArgs e)
    {
        if (_isInLayout || _isReloading || _isMeasuringItem || sender is not VisualElement ve)
            return;

        if (!_realizedIndices.TryGetValue(ve, out var idx) || idx < 0 || idx >= _flatItems.Count)
            return;

        _flatItems[idx].Measured = false;
        _positionsCalculated = false;

        if (_relayoutScheduled)
            return;

        _relayoutScheduled = true;
        var generation = _disconnectGeneration;
        CoreFoundation.DispatchQueue.MainQueue.DispatchAsync(() =>
        {
            _relayoutScheduled = false;
            if (generation != _disconnectGeneration ||
                ((IElementHandler)this).VirtualView is null ||
                ((IElementHandler)this).PlatformView is not NSScrollView platformView ||
                _isInLayout || _isReloading)
            {
                return;
            }

            var bounds = platformView.Bounds;
            if (bounds.Width <= 0 || bounds.Height <= 0)
                return;

            _isInLayout = true;
            try
            {
                var rect = new Rect(0, 0, bounds.Width, bounds.Height);
                CalculatePositions(rect);
                UpdateVisibleItems(rect);
            }
            finally
            {
                _isInLayout = false;
            }
        });
    }

    void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != VisualElement.IsEnabledProperty.PropertyName ||
            sender is not VisualElement ve ||
            !_realizedIndices.TryGetValue(ve, out var idx))
        {
            return;
        }

        if (_selectedIndices.Contains(idx))
        {
            _shownSelected.Remove(ve);
            UpdateSelectionVisual(idx, true);
        }
    }

    void PositionItem(NSView platformView, ItemInfo info, int index,
        bool isHorizontal, int span, nfloat containerWidth, nfloat containerHeight,
        nfloat hSpacing, nfloat vSpacing)
    {
        // Header/Footer always span full width/height
        if (info.IsHeader || info.IsFooter)
        {
            if (isHorizontal)
                platformView.SetLayoutFrame(new CGRect(info.Position, 0, info.Size, containerHeight));
            else
                platformView.SetLayoutFrame(new CGRect(0, info.Position, containerWidth, info.Size));
            return;
        }

        if (span > 1)
        {
            if (isHorizontal)
            {
                var rowHeight = (containerHeight - vSpacing * (span - 1)) / span;
                int row = info.CrossPosition;
                var y = row * (rowHeight + vSpacing);
                platformView.SetLayoutFrame(new CGRect(info.Position, y, info.Size, rowHeight));
            }
            else
            {
                var colWidth = (containerWidth - hSpacing * (span - 1)) / span;
                int col = info.CrossPosition;
                var x = col * (colWidth + hSpacing);
                platformView.SetLayoutFrame(new CGRect(x, info.Position, colWidth, info.Size));
            }
        }
        else if (isHorizontal)
        {
            platformView.SetLayoutFrame(new CGRect(info.Position, 0, info.Size, containerHeight));
        }
        else
        {
            platformView.SetLayoutFrame(new CGRect(0, info.Position, containerWidth, info.Size));
        }
    }

    (IView mauiView, NSView platformView) CreateOrReuseView(int index, ItemInfo info)
    {
        IView? mauiView = null;
        var template = info.Template;

        if (info.DirectView != null)
        {
            mauiView = info.DirectView;
        }
        else
        {
            // Try to reuse from recycle pool
            if (template != null && !info.IsHeader && !info.IsFooter && !info.IsGroupHeader && !info.IsGroupFooter &&
                _recyclePool.TryGetValue(template, out var pool) && pool.Count > 0)
            {
                mauiView = pool.Dequeue();
                if (mauiView is View v)
                    v.BindingContext = info.DataItem;
            }

            if (mauiView == null)
                mauiView = CreateItemView(info.DataItem, info.Template, VirtualView, info.InheritCollectionBindingContext);
        }

        if (mauiView == null)
            throw new InvalidOperationException("The collection item template did not create a view.");

        // Parent Header/Footer views that inherit CollectionView's BindingContext before creating
        // the platform tree so bindings resolve before initial measurement.
        if (info.InheritCollectionBindingContext && mauiView is Element elem && VirtualView is Element parent && elem.Parent != parent)
            parent.AddLogicalChild(elem);

        NSView pView;
        if (info.DirectView != null &&
            _realizedDirectViews.TryGetValue(mauiView, out var retained) &&
            ReferenceEquals(mauiView.Handler, retained) &&
            ReferenceEquals(retained.MauiContext, MauiContext) &&
            retained.PlatformView is NSView retainedView)
        {
            pView = retainedView;
        }
        else
        {
            if (info.DirectView != null && _realizedDirectViews.Remove(mauiView, out var stale))
                ReleaseDirectView(mauiView, stale);
            pView = mauiView.ToMacOSPlatform(MauiContext!);
            if (info.DirectView != null && mauiView.Handler is { } created)
                _realizedDirectViews[mauiView] = created;
        }

        // Add selection gesture if not a header/footer/group header/footer
        if (!info.IsGroupHeader && !info.IsGroupFooter && !info.IsHeader && !info.IsFooter)
            AddSelectionGesture(pView, info.DataItem!, index);

        return (mauiView, pView);
    }

    void RecycleView(int index, IView mauiView)
    {
        if (mauiView is VisualElement ve)
        {
            if (IsItemSelectedSupported(ve))
                SetIsItemSelected(ve, false);
            _shownSelected.Remove(ve);
        }

        var info = index >= 0 && index < _flatItems.Count ? _flatItems[index] : null;

        // App-owned Header/Footer views keep their handler; CreateOrReuseView reuses it on scroll-back.
        if (info?.DirectView != null)
            return;

        var poolable = info?.Template != null && !info.IsGroupHeader && !info.IsGroupFooter && !info.IsHeader && !info.IsFooter;
        if (!poolable)
        {
            // Header/footer and group templates are recreated from the template on scroll-back.
            mauiView.DisconnectHandlers();
            return;
        }

        if (!_recyclePool.TryGetValue(info!.Template!, out var pool))
        {
            pool = new Queue<IView>();
            _recyclePool[info.Template!] = pool;
        }

        // Keep a reasonable pool size
        if (pool.Count < 20)
            pool.Enqueue(mauiView);
        else
            mauiView.DisconnectHandlers();
    }

    #endregion

    #region Layout Helpers

    void SubscribeItemsLayout(IItemsLayout? layout)
    {
        if (ReferenceEquals(_itemsLayoutNotifier, layout))
            return;

        if (_itemsLayoutNotifier != null)
            _itemsLayoutNotifier.PropertyChanged -= OnItemsLayoutPropertyChanged;

        _itemsLayoutNotifier = layout as INotifyPropertyChanged;
        if (_itemsLayoutNotifier != null)
            _itemsLayoutNotifier.PropertyChanged += OnItemsLayoutPropertyChanged;
    }

    void OnItemsLayoutPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        InvalidateItemMeasurements();
        if (PlatformView.Bounds.Width <= 0 || PlatformView.Bounds.Height <= 0)
            return;

        var layout = (VirtualView as StructuredItemsView)?.ItemsLayout;
        var isHorizontal = GetOrientation(layout) == ItemsLayoutOrientation.Horizontal;
        PlatformView.HasVerticalScroller = !isHorizontal;
        PlatformView.HasHorizontalScroller = isHorizontal;
        if (_isInLayout)
            return;

        var rect = new Rect(0, 0, PlatformView.Bounds.Width, PlatformView.Bounds.Height);
        CalculatePositions(rect);
        UpdateVisibleItems(rect);
    }

    void InvalidateMeasurementsForConstraintChange(Rect rect)
    {
        var isHorizontal = GetOrientation((VirtualView as StructuredItemsView)?.ItemsLayout) ==
            ItemsLayoutOrientation.Horizontal;
        var constraint = (nfloat)(isHorizontal ? rect.Height : rect.Width);
        if (_lastMeasurementConstraint >= 0 &&
            (_lastMeasurementWasHorizontal != isHorizontal ||
             Math.Abs(constraint - _lastMeasurementConstraint) > 1))
        {
            InvalidateItemMeasurements();
        }
        _lastMeasurementConstraint = constraint;
        _lastMeasurementWasHorizontal = isHorizontal;
    }

    void InvalidateItemMeasurements()
    {
        foreach (var info in _flatItems)
        {
            info.Measured = false;
            info.HasMeasurement = false;
            info.Size = _estimatedItemHeight;
        }
        _positionsCalculated = false;
    }

    static nfloat MeasureItemHeight(NSView subview, nfloat width)
    {
        if (MacOSViewGeometry.TryGetHandler(subview, out var handler))
        {
            var desired = handler.GetDesiredSize((double)width, double.PositiveInfinity);
            if (desired.Height > 0 && desired.Height < 10000)
                return (nfloat)desired.Height;
        }

        var fittingSize = subview switch
        {
            MacOSContainerView container => container.SizeThatFits(new CGSize(width, nfloat.MaxValue)),
            BorderNSView border => border.SizeThatFits(new CGSize(width, nfloat.MaxValue)),
            _ => subview.IntrinsicContentSize,
        };
        var height = fittingSize.Height > 0 && fittingSize.Height < 10000
            ? fittingSize.Height : (nfloat)44;
        return height;
    }

    static nfloat MeasureItemWidth(NSView subview, nfloat height)
    {
        if (MacOSViewGeometry.TryGetHandler(subview, out var handler))
        {
            var desired = handler.GetDesiredSize(double.PositiveInfinity, (double)height);
            if (desired.Width > 0 && desired.Width < 10000)
                return (nfloat)desired.Width;
        }

        var fittingSize = subview switch
        {
            MacOSContainerView container => container.SizeThatFits(new CGSize(nfloat.MaxValue, height)),
            BorderNSView border => border.SizeThatFits(new CGSize(nfloat.MaxValue, height)),
            _ => subview.IntrinsicContentSize,
        };
        var width = fittingSize.Width > 0 && fittingSize.Width < 10000
            ? fittingSize.Width : (nfloat)120;
        return width;
    }

    static ItemsLayoutOrientation GetOrientation(IItemsLayout? layout) => layout switch
    {
        LinearItemsLayout linear => linear.Orientation,
        GridItemsLayout grid => grid.Orientation,
        _ => ItemsLayoutOrientation.Vertical,
    };

    static int GetSpan(IItemsLayout? layout) => layout is GridItemsLayout grid ? grid.Span : 1;

    static double GetItemSpacing(IItemsLayout? layout) => layout switch
    {
        LinearItemsLayout linear => linear.ItemSpacing,
        GridItemsLayout grid => grid.HorizontalItemSpacing,
        _ => 0,
    };

    static double GetLineSpacing(IItemsLayout? layout) => layout switch
    {
        GridItemsLayout grid => grid.VerticalItemSpacing,
        _ => 0,
    };

    #endregion

    #region Property Mappers

    public static void MapItemsSource(CollectionViewHandler handler, CollectionView view)
        => handler.ReloadItems();

    public static void MapItemTemplate(CollectionViewHandler handler, CollectionView view)
        => handler.ReloadItems();

    public static void MapItemsLayout(CollectionViewHandler handler, CollectionView view)
    {
        var layout = view.ItemsLayout;
        handler.SubscribeItemsLayout(layout);
        var isHorizontal = GetOrientation(layout) == ItemsLayoutOrientation.Horizontal;
        handler.PlatformView.HasVerticalScroller = !isHorizontal;
        handler.PlatformView.HasHorizontalScroller = isHorizontal;
        handler.InvalidateItemMeasurements();

        if (handler.PlatformView.Bounds.Width > 0)
        {
            var rect = new Rect(0, 0, handler.PlatformView.Bounds.Width, handler.PlatformView.Bounds.Height);
            handler.CalculatePositions(rect);
            handler.UpdateVisibleItems(rect);
        }

        // The layout (notably orientation) changes which axis is content-sized, so the
        // parent must remeasure even when this list was not content-sized before.
        handler.InvalidateContentMeasure();
    }

    public static void MapSelectionMode(CollectionViewHandler handler, CollectionView view)
    {
        handler.SyncSelectionFromVirtualView();
    }

    public static void MapSelectedItem(CollectionViewHandler handler, CollectionView view)
    {
        handler.SyncSelectionFromVirtualView();
    }

    public static void MapSelectedItems(CollectionViewHandler handler, CollectionView view)
    {
        handler.SyncSelectionFromVirtualView();
    }
    public static void MapIsGrouped(CollectionViewHandler handler, CollectionView view)
        => handler.ReloadItems();
    public static void MapGroupHeaderTemplate(CollectionViewHandler handler, CollectionView view)
        => handler.ReloadItems();
    public static void MapGroupFooterTemplate(CollectionViewHandler handler, CollectionView view)
        => handler.ReloadItems();

    public static void MapEmptyView(CollectionViewHandler handler, CollectionView view)
    {
        var rect = new Rect(0, 0, handler.PlatformView.Bounds.Width, handler.PlatformView.Bounds.Height);
        handler.UpdateEmptyView(rect);
    }

    public static void MapHeaderFooter(CollectionViewHandler handler, CollectionView view)
    {
        if (!handler._isReloading)
            handler.UpdateHeaderFooter();
    }

    public static void MapScrollTo(CollectionViewHandler handler, CollectionView view, object? arg)
    {
        if (arg is ScrollToRequestEventArgs scrollArgs)
        {
            handler.HandleScrollTo(scrollArgs);
        }
    }

    #endregion

    #region EmptyView

    void UpdateEmptyView(Rect rect)
    {
        var hasItems = _flatItems.Count > 0;

        if (hasItems)
        {
            RemoveEmptyView();
            return;
        }

        // Show empty view
        if (_emptyView != null)
            return; // already showing

        var emptyView = VirtualView?.EmptyView;
        var emptyTemplate = VirtualView?.EmptyViewTemplate;

        IView? mauiView = null;
        if (emptyTemplate != null)
        {
            var effectiveTemplate = emptyTemplate is DataTemplateSelector sel
                ? sel.SelectTemplate(emptyView, VirtualView!)
                : emptyTemplate;
            var content = effectiveTemplate?.CreateContent();
            if (content is View v)
            {
                if (emptyView != null)
                    v.BindingContext = emptyView;
                mauiView = v;
            }
        }
        else if (emptyView is IView ev)
        {
            mauiView = ev;
        }
        else if (emptyView is string text)
        {
            mauiView = new Label
            {
                Text = text,
                HorizontalTextAlignment = TextAlignment.Center,
                VerticalTextAlignment = TextAlignment.Center,
                TextColor = Colors.Gray,
                FontSize = 16,
            };
        }

        if (mauiView != null && MauiContext != null)
        {
            _emptyMauiView = mauiView;
            if (mauiView is Element elem && VirtualView is Element parent && elem.Parent != parent)
                parent.AddLogicalChild(elem);
            _emptyView = mauiView.ToMacOSPlatform(MauiContext);
            _documentView?.AddSubview(_emptyView);
            LayoutEmptyView(rect);
        }
    }

    void RemoveEmptyView()
    {
        if (_emptyView != null)
        {
            _emptyView.RemoveFromSuperview();
            if (_emptyMauiView is Element elem && ((IElementHandler)this).VirtualView is Element parent && elem.Parent == parent)
                parent.RemoveLogicalChild(elem);
            _emptyMauiView?.DisconnectHandlers();
            _emptyView = null;
            _emptyMauiView = null;
        }
    }

    void LayoutEmptyView(Rect rect)
    {
        if (_emptyView == null || _documentView == null)
            return;

        var width = rect.Width > 0 ? rect.Width : PlatformView.Bounds.Width;
        var height = rect.Height > 0 ? rect.Height : PlatformView.Bounds.Height;

        _emptyView.SetLayoutFrame(new CGRect(0, 0, width, height));
        _documentView.Frame = new CGRect(0, 0, width, height);

        if (_emptyMauiView != null)
        {
            _emptyMauiView.Measure(width, height);
            _emptyMauiView.Arrange(new Rect(0, 0, width, height));
        }
    }

    #endregion

    #region Header/Footer

    void UpdateHeaderFooter()
        => ReloadItems();

    #endregion

    #region ScrollTo

    void HandleScrollTo(ScrollToRequestEventArgs args)
    {
        if (_documentView == null || _flatItems.Count == 0)
            return;

        int targetIndex = -1;

        if (args.Mode == ScrollToMode.Position)
        {
            targetIndex = args.Index;
        }
        else if (args.Mode == ScrollToMode.Element && args.Item != null)
        {
            for (int i = 0; i < _flatItems.Count; i++)
            {
                if (Equals(_flatItems[i].DataItem, args.Item))
                {
                    targetIndex = i;
                    break;
                }
            }
        }

        if (targetIndex < 0 || targetIndex >= _flatItems.Count)
            return;

        var info = _flatItems[targetIndex];
        var layout = (VirtualView as StructuredItemsView)?.ItemsLayout;
        var isHorizontal = GetOrientation(layout) == ItemsLayoutOrientation.Horizontal;

        var scrollPosition = info.Position;

        // Adjust based on ScrollToPosition
        var visibleRect = PlatformView.ContentView.Bounds;
        if (isHorizontal)
        {
            var targetX = args.ScrollToPosition switch
            {
                ScrollToPosition.Start => scrollPosition,
                ScrollToPosition.Center => scrollPosition - ((nfloat)visibleRect.Width - info.Size) / 2,
                ScrollToPosition.End => scrollPosition - (nfloat)visibleRect.Width + info.Size,
                ScrollToPosition.MakeVisible when scrollPosition < (nfloat)visibleRect.X => scrollPosition,
                ScrollToPosition.MakeVisible when scrollPosition + info.Size > (nfloat)(visibleRect.X + visibleRect.Width) =>
                    scrollPosition - (nfloat)visibleRect.Width + info.Size,
                _ => (nfloat)visibleRect.X,
            };
            var point = new CGPoint(Math.Max(0, (double)targetX), visibleRect.Y);
            ScrollToPoint(point, args.IsAnimated);
        }
        else
        {
            var targetY = args.ScrollToPosition switch
            {
                ScrollToPosition.Start => scrollPosition,
                ScrollToPosition.Center => scrollPosition - ((nfloat)visibleRect.Height - info.Size) / 2,
                ScrollToPosition.End => scrollPosition - (nfloat)visibleRect.Height + info.Size,
                ScrollToPosition.MakeVisible when scrollPosition < (nfloat)visibleRect.Y => scrollPosition,
                ScrollToPosition.MakeVisible when scrollPosition + info.Size > (nfloat)(visibleRect.Y + visibleRect.Height) =>
                    scrollPosition - (nfloat)visibleRect.Height + info.Size,
                _ => (nfloat)visibleRect.Y,
            };
            var point = new CGPoint(visibleRect.X, Math.Max(0, (double)targetY));
            ScrollToPoint(point, args.IsAnimated);
        }

        PlatformView.ReflectScrolledClipView(PlatformView.ContentView);
        UpdateVisibleItems();
    }

    void ScrollToPoint(CGPoint point, bool animated)
    {
        if (animated)
        {
            NSAnimationContext.BeginGrouping();
            NSAnimationContext.CurrentContext.Duration = 0.3;
            NSAnimationContext.CurrentContext.AllowsImplicitAnimation = true;
            PlatformView.ContentView.ScrollToPoint(point);
            NSAnimationContext.EndGrouping();
        }
        else
        {
            PlatformView.ContentView.ScrollToPoint(point);
        }
    }

    #endregion

    #region RemainingItemsThreshold

    void CheckRemainingItemsThreshold()
    {
        if (VirtualView is not ItemsView itemsView)
            return;

        var threshold = itemsView.RemainingItemsThreshold;
        if (threshold < 0) return;

        var layout = (VirtualView as StructuredItemsView)?.ItemsLayout;
        var isHorizontal = GetOrientation(layout) == ItemsLayoutOrientation.Horizontal;
        var visibleRect = PlatformView.ContentView.Bounds;

        // Find the last visible item index
        int lastVisibleIndex = -1;
        foreach (var kvp in _visibleViews)
        {
            if (kvp.Key > lastVisibleIndex)
                lastVisibleIndex = kvp.Key;
        }

        if (lastVisibleIndex < 0) return;

        var remainingItems = _flatItems.Count - lastVisibleIndex - 1;
        if (remainingItems <= threshold && !_remainingThresholdFired)
        {
            _remainingThresholdFired = true;
            itemsView.SendRemainingItemsThresholdReached();
        }
        else if (remainingItems > threshold)
        {
            _remainingThresholdFired = false;
        }
    }

    #endregion

    #region Data Loading

    void UnsubscribeCollection()
    {
        if (_observableSource != null)
        {
            _observableSource.CollectionChanged -= OnCollectionChanged;
            _observableSource = null;
        }
    }

    void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        => ReloadItems();

    void ReloadItems()
    {
        if (_itemsContainer == null || MauiContext == null || _isReloading)
            return;

        _isReloading = true;
        try
        {
            ReloadItemsCore();
            // Only content-sized lists change their desired size with their items;
            // skip page-wide relayout for lists sized by their parent.
            if (_measureContent)
                InvalidateContentMeasure();
        }
        finally
        {
            _isReloading = false;
        }
    }

    void ReloadItemsCore()
    {

        UnsubscribeCollection();

        // Collection changes rebuild every row; keep app-owned Header/Footer handlers so those views
        // are re-attached rather than getting a new handler on every change.
        ClearRealizedAndPooledViews(keepDirectViewHandlers: true);
        _flatItems.Clear();
        _selectedIndices.Clear();
        _lastUserSelectedIndex = null;
        _positionsCalculated = false;
        _remainingThresholdFired = false;
        RemoveEmptyView();

        var itemsSource = VirtualView?.ItemsSource;
        if (itemsSource == null)
        {
            ReleaseStaleDirectViews();
            var rect = new Rect(0, 0, PlatformView.Bounds.Width, PlatformView.Bounds.Height);
            UpdateEmptyView(rect);
            return;
        }

        if (itemsSource is INotifyCollectionChanged observable)
        {
            _observableSource = observable;
            _observableSource.CollectionChanged += OnCollectionChanged;
        }

        var isGrouped = (VirtualView as GroupableItemsView)?.IsGrouped ?? false;
        var template = VirtualView?.ItemTemplate;
        var groupHeaderTemplate = (VirtualView as GroupableItemsView)?.GroupHeaderTemplate;
        var groupFooterTemplate = (VirtualView as GroupableItemsView)?.GroupFooterTemplate;

        if (isGrouped)
        {
            foreach (var group in itemsSource)
            {
                if (groupHeaderTemplate != null)
                {
                    _flatItems.Add(new ItemInfo
                    {
                        DataItem = group,
                        Template = groupHeaderTemplate,
                        IsGroupHeader = true,
                        Size = _estimatedItemHeight,
                    });
                }

                if (group is IEnumerable groupItems)
                {
                    foreach (var item in groupItems)
                    {
                        var resolvedTemplate = template is DataTemplateSelector sel
                            ? sel.SelectTemplate(item, VirtualView!) : template;
                        _flatItems.Add(new ItemInfo
                        {
                            DataItem = item,
                            Template = resolvedTemplate,
                            Size = _estimatedItemHeight,
                        });
                    }
                }

                if (groupFooterTemplate != null)
                {
                    _flatItems.Add(new ItemInfo
                    {
                        DataItem = group,
                        Template = groupFooterTemplate,
                        IsGroupFooter = true,
                        Size = _estimatedItemHeight,
                    });
                }
            }
        }
        else
        {
            foreach (var item in itemsSource)
            {
                var resolvedTemplate = template is DataTemplateSelector sel
                    ? sel.SelectTemplate(item, VirtualView!) : template;
                _flatItems.Add(new ItemInfo
                {
                    DataItem = item,
                    Template = resolvedTemplate,
                    Size = _estimatedItemHeight,
                });
            }
        }

        // Add header/footer as items in the flat list
        var structured = VirtualView as StructuredItemsView;
        if (structured != null)
        {
            var headerInfo = CreateHeaderFooterItemInfo(structured.Header, structured.HeaderTemplate, isHeader: true, _estimatedItemHeight);
            if (headerInfo != null)
                _flatItems.Insert(0, headerInfo);

            var footerInfo = CreateHeaderFooterItemInfo(structured.Footer, structured.FooterTemplate, isHeader: false, _estimatedItemHeight);
            if (footerInfo != null)
                _flatItems.Add(footerInfo);
        }

        ReleaseStaleDirectViews();
        SyncSelectionFromVirtualView();

        if (PlatformView.Bounds.Width > 0)
        {
            var rect = new Rect(0, 0, PlatformView.Bounds.Width, PlatformView.Bounds.Height);
            CalculatePositions(rect);
            UpdateVisibleItems();
        }
    }

    void ReleaseStaleDirectViews()
    {
        var current = new HashSet<IView>(
            _flatItems.Where(info => info.DirectView != null).Select(info => info.DirectView!),
            ReferenceEqualityComparer.Instance);
        foreach (var (stale, retained) in _realizedDirectViews.Where(entry => !current.Contains(entry.Key)).ToList())
        {
            _realizedDirectViews.Remove(stale);
            ReleaseDirectView(stale, retained);
        }
    }

    void AddSelectionGesture(NSView platformView, object item, int flatIndex)
    {
        // Remove only our own selection click recognizers to avoid duplicates.
        // Do NOT remove MacOSTapGestureRecognizer instances — those are MAUI
        // TapGestureRecognizers from the DataTemplate and must be preserved.
        if (platformView.GestureRecognizers is { Length: > 0 })
        {
            foreach (var g in platformView.GestureRecognizers.OfType<NSClickGestureRecognizer>().ToArray())
            {
                if (g is not MacOSTapGestureRecognizer)
                    platformView.RemoveGestureRecognizer(g);
            }
        }

        var clickRecognizer = new NSClickGestureRecognizer(() =>
        {
            // Read current mode at tap time, not at setup time
            var currentMode = (VirtualView as SelectableItemsView)?.SelectionMode ?? SelectionMode.None;
            if (currentMode == SelectionMode.None || VirtualView is not SelectableItemsView selectable)
                return;

            if (currentMode == SelectionMode.Single)
            {
                _lastUserSelectedIndex = flatIndex;
                _isUpdatingSelection = true;
                try
                {
                    selectable.SelectedItem = item;
                }
                finally
                {
                    _isUpdatingSelection = false;
                }
                SyncSelectionFromVirtualView(preferredIndex: flatIndex);
            }
            else if (currentMode == SelectionMode.Multiple)
            {
                var wasSelected = _selectedIndices.Contains(flatIndex);
                _isUpdatingSelection = true;
                try
                {
                    if (wasSelected)
                        RemoveFromSelectedItems(selectable, item);
                    else
                        AddToSelectedItems(selectable, item);
                }
                finally
                {
                    _isUpdatingSelection = false;
                }

                SyncSelectionFromVirtualView(toggledIndex: flatIndex, toggledSelected: !wasSelected);
            }
        });

        // Allow simultaneous recognition only with MacOSTapGestureRecognizer
        // so MAUI TapGestureRecognizers on the same view also fire.
        clickRecognizer.ShouldRecognizeSimultaneously = (self, other) =>
            other is MacOSTapGestureRecognizer;

        platformView.AddGestureRecognizer(clickRecognizer);
    }

    static void AddToSelectedItems(SelectableItemsView selectable, object item)
    {
        if (selectable.SelectedItems is not { } selectedList)
        {
            selectable.SelectedItems = new List<object> { item };
            return;
        }

        if (!selectedList.IsReadOnly)
        {
            try
            {
                selectedList.Add(item);
                return;
            }
            catch (NotSupportedException)
            {
                // SelectionList.IsReadOnly returns false even when wrapping a fixed-size array.
            }
        }

        var updated = new List<object>(selectedList) { item };
        selectable.SelectedItems = updated;
    }

    static void RemoveFromSelectedItems(SelectableItemsView selectable, object item)
    {
        if (selectable.SelectedItems is not { } selectedList)
            return;

        var removeAt = FindMatchingListIndex(selectedList, item);
        if (removeAt < 0)
            return;

        if (!selectedList.IsReadOnly)
        {
            try
            {
                selectedList.RemoveAt(removeAt);
                return;
            }
            catch (NotSupportedException)
            {
                // SelectionList.IsReadOnly returns false even when wrapping a fixed-size array.
            }
        }

        var updated = new List<object>(selectedList);
        updated.RemoveAt(removeAt);
        selectable.SelectedItems = updated;
    }

    static int FindExactReferenceIndex(IList<object> list, object item)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (ReferenceEquals(list[i], item))
                return i;
        }
        return -1;
    }

    static int FindMatchingListIndex(IList<object> list, object item)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (ReferenceEquals(list[i], item))
                return i;
        }
        for (int i = 0; i < list.Count; i++)
        {
            if (Equals(list[i], item))
                return i;
        }
        return -1;
    }

    void SyncSelectionFromVirtualView(int? preferredIndex = null, int? toggledIndex = null, bool? toggledSelected = null)
    {
        if (_isUpdatingSelection)
            return;

        _isUpdatingSelection = true;
        try
        {
            var previousSelected = new HashSet<int>(_selectedIndices);
            _selectedIndices.Clear();

            if (VirtualView is SelectableItemsView selectable && selectable.SelectionMode != SelectionMode.None)
            {
                if (selectable.SelectionMode == SelectionMode.Single)
                {
                    var selectedItem = selectable.SelectedItem;
                    if (selectedItem != null)
                    {
                        if (preferredIndex is int pref && IsSelectableDataItem(pref) && Equals(_flatItems[pref].DataItem, selectedItem))
                        {
                            _selectedIndices.Add(pref);
                            _lastUserSelectedIndex = pref;
                        }
                        else if (_lastUserSelectedIndex is int prevUser &&
                                 IsSelectableDataItem(prevUser) &&
                                 ReferenceEquals(_flatItems[prevUser].DataItem, selectedItem))
                        {
                            _selectedIndices.Add(prevUser);
                        }
                        else
                        {
                            int? refMatch = FindFirstMatchingDataIndex(selectedItem, preferReference: true);
                            if (refMatch is int rm)
                            {
                                _selectedIndices.Add(rm);
                                _lastUserSelectedIndex = null;
                            }
                            else if (_lastUserSelectedIndex is int prevVal &&
                                     IsSelectableDataItem(prevVal) &&
                                     Equals(_flatItems[prevVal].DataItem, selectedItem))
                            {
                                _selectedIndices.Add(prevVal);
                            }
                            else
                            {
                                _lastUserSelectedIndex = null;
                                int? valMatch = FindFirstMatchingDataIndex(selectedItem, preferReference: false);
                                if (valMatch is int vm)
                                    _selectedIndices.Add(vm);
                            }
                        }
                    }
                    else
                    {
                        _lastUserSelectedIndex = null;
                    }
                }
                else if (selectable.SelectionMode == SelectionMode.Multiple)
                {
                    _lastUserSelectedIndex = null;
                    var selectedItems = selectable.SelectedItems;
                    if (selectedItems != null && selectedItems.Count > 0)
                    {
                        var remaining = new List<object>(selectedItems);

                        if (toggledIndex is int ti && toggledSelected == true && IsSelectableDataItem(ti))
                        {
                            var matchIdx = FindMatchingListIndex(remaining, _flatItems[ti].DataItem!);
                            if (matchIdx >= 0)
                            {
                                _selectedIndices.Add(ti);
                                remaining.RemoveAt(matchIdx);
                            }
                        }

                        // Pass 1: Match exact references across all rows before any value-equality fallback.
                        foreach (var prev in previousSelected.OrderBy(x => x).Where(p => CanKeepPreviousRow(p, toggledIndex, toggledSelected)))
                        {
                            var matchIdx = FindExactReferenceIndex(remaining, _flatItems[prev].DataItem!);
                            if (matchIdx >= 0)
                            {
                                _selectedIndices.Add(prev);
                                remaining.RemoveAt(matchIdx);
                            }
                        }

                        Dictionary<object, Queue<int>>? rowsByReference = null;
                        for (int r = 0; r < remaining.Count;)
                        {
                            var matched = FindUnselectedRowByReference(remaining[r], remaining, ref rowsByReference);
                            if (matched is int m)
                            {
                                _selectedIndices.Add(m);
                                remaining.RemoveAt(r);
                            }
                            else
                            {
                                r++;
                            }
                        }

                        // Pass 2: Value-equality fallback for remaining unmatched entries.
                        foreach (var prev in previousSelected.OrderBy(x => x).Where(p => CanKeepPreviousRow(p, toggledIndex, toggledSelected)))
                        {
                            var matchIdx = FindMatchingListIndex(remaining, _flatItems[prev].DataItem!);
                            if (matchIdx >= 0)
                            {
                                _selectedIndices.Add(prev);
                                remaining.RemoveAt(matchIdx);
                            }
                        }

                        foreach (var entry in remaining)
                        {
                            var matched = FindUnselectedMatchingDataIndex(entry, preferReference: false);
                            if (matched is int m)
                                _selectedIndices.Add(m);
                        }
                    }
                }
            }
            else
            {
                _lastUserSelectedIndex = null;
            }

            foreach (var prev in previousSelected)
            {
                if (!_selectedIndices.Contains(prev))
                    UpdateSelectionVisual(prev, false);
            }

            foreach (var curr in _selectedIndices)
                UpdateSelectionVisual(curr, true);
        }
        finally
        {
            _isUpdatingSelection = false;
        }
    }

    bool IsSelectableDataItem(int idx) =>
        idx >= 0 && idx < _flatItems.Count &&
        !_flatItems[idx].IsHeader && !_flatItems[idx].IsFooter &&
        !_flatItems[idx].IsGroupHeader && !_flatItems[idx].IsGroupFooter;

    bool CanKeepPreviousRow(int prev, int? toggledIndex, bool? toggledSelected) =>
        !(toggledIndex == prev && toggledSelected == false) &&
        IsSelectableDataItem(prev) &&
        !_selectedIndices.Contains(prev);

    static bool DataItemMatches(object? item, object? target, bool preferReference) =>
        preferReference ? ReferenceEquals(item, target) : Equals(item, target);

    int? FindFirstMatchingDataIndex(object target, bool preferReference)
    {
        for (int i = 0; i < _flatItems.Count; i++)
        {
            if (IsSelectableDataItem(i) && DataItemMatches(_flatItems[i].DataItem, target, preferReference))
                return i;
        }
        return null;
    }

    int? FindUnselectedMatchingDataIndex(object? target, bool preferReference)
    {
        for (int i = 0; i < _flatItems.Count; i++)
        {
            if (IsSelectableDataItem(i) && !_selectedIndices.Contains(i) &&
                DataItemMatches(_flatItems[i].DataItem, target, preferReference))
            {
                return i;
            }
        }
        return null;
    }

    // Reference lookups for Multiple selection. One pass over the rows indexes only the references still
    // being matched, instead of scanning every row once per selected item.
    int? FindUnselectedRowByReference(object? target, IEnumerable<object> targets, ref Dictionary<object, Queue<int>>? rowsByReference)
    {
        if (target is null)
            return FindUnselectedMatchingDataIndex(target, preferReference: true);

        rowsByReference ??= BuildRowsByReference(targets);
        if (!rowsByReference.TryGetValue(target, out var rows))
            return null;

        while (rows.Count > 0)
        {
            var row = rows.Dequeue();
            if (!_selectedIndices.Contains(row))
                return row;
        }

        return null;
    }

    Dictionary<object, Queue<int>> BuildRowsByReference(IEnumerable<object> targets)
    {
        var rowsByReference = new Dictionary<object, Queue<int>>(ReferenceEqualityComparer.Instance);
        foreach (var target in targets.Where(target => target is not null))
            rowsByReference.TryAdd(target, new Queue<int>());

        for (int i = 0; i < _flatItems.Count; i++)
        {
            if (IsSelectableDataItem(i) && _flatItems[i].DataItem is { } item &&
                rowsByReference.TryGetValue(item, out var rows))
            {
                rows.Enqueue(i);
            }
        }
        return rowsByReference;
    }

    static ItemInfo? CreateHeaderFooterItemInfo(object? content, DataTemplate? template, bool isHeader, nfloat estimatedSize)
    {
        if (template != null)
        {
            return new ItemInfo
            {
                DataItem = content,
                Template = template,
                IsHeader = isHeader,
                IsFooter = !isHeader,
                InheritCollectionBindingContext = content is null,
                Size = estimatedSize,
            };
        }

        if (content is View view)
        {
            return new ItemInfo
            {
                DataItem = view,
                DirectView = view,
                IsHeader = isHeader,
                IsFooter = !isHeader,
                InheritCollectionBindingContext = true,
                Size = estimatedSize,
            };
        }

        if (content is string text)
        {
            return new ItemInfo
            {
                DataItem = text,
                Template = new DataTemplate(() => new Label { Text = text, FontAttributes = FontAttributes.Bold, Margin = new Thickness(8) }),
                IsHeader = isHeader,
                IsFooter = !isHeader,
                InheritCollectionBindingContext = true,
                Size = estimatedSize,
            };
        }

        if (content != null)
        {
            return new ItemInfo
            {
                DataItem = content,
                Template = new DataTemplate(() => new Label { Text = content.ToString(), Margin = new Thickness(8) }),
                IsHeader = isHeader,
                IsFooter = !isHeader,
                InheritCollectionBindingContext = true,
                Size = estimatedSize,
            };
        }

        return null;
    }

    void UpdateSelectionVisual(int flatIndex, bool selected)
    {
        if (!_visibleViews.TryGetValue(flatIndex, out var entry))
            return;

        var (mauiView, platformView) = entry;
        var visualElement = mauiView as VisualElement;
        var usesVsmBackground = visualElement != null && IsUsingVSMForSelectionColor(visualElement);

        if (visualElement != null)
        {
            if (IsItemSelectedSupported(visualElement))
            {
                SetIsItemSelected(visualElement, selected);
            }
            else
            {
                var shown = _shownSelected.GetValue(visualElement, _ => new StrongBox<bool>(false));
                if (shown.Value != selected)
                {
                    shown.Value = selected;
                    var targetState = selected
                        ? VisualStateManager.CommonStates.Selected
                        : (visualElement.IsEnabled ? VisualStateManager.CommonStates.Normal : VisualStateManager.CommonStates.Disabled);
                    VisualStateManager.GoToState(visualElement, targetState);
                }
            }
        }

        if (usesVsmBackground)
        {
            // Match MAUI iOS TemplatedCell2: when the template defines a Selected visual state
            // setting Background or BackgroundColor, do not override it with the native tint.
            return;
        }

        if (!platformView.WantsLayer)
            platformView.WantsLayer = true;

        if (platformView.Layer == null)
            return;

        if (selected)
        {
            platformView.Layer.BackgroundColor = NSColor.SelectedContentBackground.ColorWithAlphaComponent(0.2f).CGColor;
        }
        else
        {
            platformView.Layer.BackgroundColor = null;
            if (mauiView.Handler != null)
                mauiView.Handler.UpdateValue(nameof(IView.Background));
        }
    }

    static bool IsUsingVSMForSelectionColor(VisualElement element) =>
        VisualStateManager.GetVisualStateGroups(element)
            .SelectMany(group => group.States)
            .Where(state => state.Name == VisualStateManager.CommonStates.Selected)
            .SelectMany(state => state.Setters)
            .Any(setter => setter.Property?.PropertyName == VisualElement.BackgroundColorProperty.PropertyName ||
                           setter.Property?.PropertyName == VisualElement.BackgroundProperty.PropertyName);

    static IView? CreateItemView(object? item, DataTemplate? template, CollectionView? collectionView, bool inheritCollectionBindingContext = false)
    {
        if (template != null)
        {
            var effectiveTemplate = template is DataTemplateSelector sel && collectionView != null
                ? sel.SelectTemplate(item, collectionView)
                : template;
            var content = effectiveTemplate?.CreateContent();
            if (content is View view)
            {
                if (!inheritCollectionBindingContext)
                    view.BindingContext = item;
                return view;
            }
        }

        return new Label { Text = item?.ToString() ?? string.Empty };
    }

    #endregion
}
