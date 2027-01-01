using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Dispatching;
using Microsoft.Maui.Handlers;
using Microsoft.Maui.Platform;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Markup;
using Windows.UI.Xaml.Media;
using MauiView = Microsoft.Maui.Controls.View;
using NativeListView = Windows.UI.Xaml.Controls.ListView;
using NativeSelectionMode = Windows.UI.Xaml.Controls.ListViewSelectionMode;

namespace Microsoft.Maui.Platforms.Windows.UWP.Handlers;

public sealed class CollectionViewHandler : UWPViewHandler<CollectionView, NativeListView>
{
    public static readonly IPropertyMapper<CollectionView, CollectionViewHandler> Mapper =
        new PropertyMapper<CollectionView, CollectionViewHandler>(UWPViewMappers.Properties)
        {
            [nameof(ItemsView.ItemsSource)] = MapItemsSource,
            [nameof(ItemsView.ItemTemplate)] = MapTemplate,
            [nameof(GroupableItemsView.IsGrouped)] = MapConfiguration,
            [nameof(GroupableItemsView.GroupHeaderTemplate)] = MapConfiguration,
            [nameof(GroupableItemsView.GroupFooterTemplate)] = MapConfiguration,
            [nameof(StructuredItemsView.ItemsLayout)] = MapConfiguration,
            [nameof(StructuredItemsView.ItemSizingStrategy)] = MapConfiguration,
            [nameof(StructuredItemsView.Header)] = MapConfiguration,
            [nameof(StructuredItemsView.Footer)] = MapConfiguration,
            [nameof(StructuredItemsView.HeaderTemplate)] = MapConfiguration,
            [nameof(StructuredItemsView.FooterTemplate)] = MapConfiguration,
            [nameof(ItemsView.EmptyView)] = MapConfiguration,
            [nameof(ItemsView.EmptyViewTemplate)] = MapConfiguration,
            [nameof(ItemsView.RemainingItemsThreshold)] = MapConfiguration,
            [nameof(ItemsView.ItemsUpdatingScrollMode)] = MapConfiguration,
            [nameof(ItemsView.VerticalScrollBarVisibility)] = MapScrollBars,
            [nameof(ItemsView.HorizontalScrollBarVisibility)] = MapScrollBars,
            [nameof(SelectableItemsView.SelectionMode)] = MapSelection,
            [nameof(SelectableItemsView.SelectedItem)] = MapSelection,
            [nameof(SelectableItemsView.SelectedItems)] = MapSelection,
        };

    readonly List<Entry> _items = [];
    readonly Dictionary<SelectorItem, MauiView?> _realized = [];
    readonly Dictionary<SelectorItem, PendingContainer> _pendingContainers = [];
    readonly CollectionUpdateQueue _updates = new();
    INotifyCollectionChanged? _source;
    NotifyCollectionChangedEventHandler? _sourceHandler;
    BindableObject? _layout;
    ScrollViewer? _scroller;
    long _nextId;
    int _sourceVersion;
    int _selectionUpdateDepth;
    bool _selectionDirty;
    bool _waitingForScroller;
    double _lastHorizontalOffset;
    double _lastVerticalOffset;
    PendingScroll? _pendingScroll;

    sealed record Entry(long Id, object? Value);
    sealed record PendingScroll(long Id, ScrollToPosition Position, bool Animated);
    sealed record PendingContainer(long Id, EventHandler<object> LayoutUpdated);

    public CollectionViewHandler() : base(Mapper) { }

    public override void SetVirtualView(IView view)
    {
        var oldView = ((IElementHandler)this).VirtualView as CollectionView;
        var rebind = oldView is not null && !ReferenceEquals(oldView, view);
        if (rebind)
        {
            DetachSource();
            if (_layout is not null)
                _layout.PropertyChanged -= OnLayoutChanged;
            _layout = null;
            oldView!.ScrollToRequested -= OnScrollToRequested;
            CancelPendingScroll(PlatformView);
            ClearRealized();
            _selectionUpdateDepth++;
            try
            {
                PlatformView.Items.Clear();
                _items.Clear();
            }
            finally
            {
                _selectionUpdateDepth--;
                _selectionDirty = false;
            }
        }
        base.SetVirtualView(view);
        if (rebind)
            VirtualView.ScrollToRequested += OnScrollToRequested;
    }

    protected override NativeListView CreatePlatformView() => new()
    {
        ItemTemplate = (global::Windows.UI.Xaml.DataTemplate)XamlReader.Load(
            "<DataTemplate xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\">" +
            "<ContentControl HorizontalContentAlignment=\"Stretch\"/></DataTemplate>"),
        HorizontalContentAlignment = HorizontalAlignment.Stretch,
        IsItemClickEnabled = false,
    };

    protected override void ConnectHandler(NativeListView platformView)
    {
        base.ConnectHandler(platformView);
        platformView.ContainerContentChanging += OnContainerContentChanging;
        platformView.SelectionChanged += OnSelectionChanged;
        platformView.Loaded += OnLoaded;
        platformView.Unloaded += OnUnloaded;
        VirtualView.ScrollToRequested += OnScrollToRequested;
    }

    protected override void DisconnectHandler(NativeListView platformView)
    {
        DetachSource();
        if (_layout is not null)
            _layout.PropertyChanged -= OnLayoutChanged;
        _layout = null;
        VirtualView.ScrollToRequested -= OnScrollToRequested;
        platformView.ContainerContentChanging -= OnContainerContentChanging;
        platformView.SelectionChanged -= OnSelectionChanged;
        platformView.Loaded -= OnLoaded;
        platformView.Unloaded -= OnUnloaded;
        CancelPendingScroll(platformView);
        DetachScrollViewer(platformView);
        ClearRealized();
        platformView.Items.Clear();
        _items.Clear();
        base.DisconnectHandler(platformView);
    }

    static void MapConfiguration(CollectionViewHandler handler, CollectionView view)
    {
        CollectionViewConfiguration.Validate(view);
        if (ReferenceEquals(handler._layout, view.ItemsLayout))
            return;
        if (handler._layout is not null)
            handler._layout.PropertyChanged -= handler.OnLayoutChanged;
        handler._layout = view.ItemsLayout as BindableObject;
        if (handler._layout is not null)
            handler._layout.PropertyChanged += handler.OnLayoutChanged;
    }

    void OnLayoutChanged(object? sender, PropertyChangedEventArgs args) =>
        CollectionViewConfiguration.Validate(VirtualView);

    static void MapScrollBars(CollectionViewHandler handler, CollectionView view)
    {
        ScrollViewer.SetVerticalScrollBarVisibility(handler.PlatformView, ConvertScrollBar(view.VerticalScrollBarVisibility));
        ScrollViewer.SetHorizontalScrollBarVisibility(handler.PlatformView, ConvertScrollBar(view.HorizontalScrollBarVisibility));
    }

    static global::Windows.UI.Xaml.Controls.ScrollBarVisibility ConvertScrollBar(Microsoft.Maui.ScrollBarVisibility visibility) =>
        visibility switch
        {
            Microsoft.Maui.ScrollBarVisibility.Always => global::Windows.UI.Xaml.Controls.ScrollBarVisibility.Visible,
            Microsoft.Maui.ScrollBarVisibility.Never => global::Windows.UI.Xaml.Controls.ScrollBarVisibility.Hidden,
            _ => global::Windows.UI.Xaml.Controls.ScrollBarVisibility.Auto,
        };

    static void MapItemsSource(CollectionViewHandler handler, CollectionView view)
    {
        CollectionViewConfiguration.Validate(view);
        handler.DetachSource();
        handler._source = view.ItemsSource as INotifyCollectionChanged;
        if (handler._source is not null)
        {
            var version = handler._sourceVersion;
            var dispatcher = view.Dispatcher;
            handler._sourceHandler = (sender, args) => handler.OnCollectionChanged(sender, args, version, dispatcher);
            handler._source.CollectionChanged += handler._sourceHandler;
        }
        handler.ResetItems(view.ItemsSource);
    }

    void DetachSource()
    {
        _sourceVersion++;
        if (_source is not null && _sourceHandler is not null)
            _source.CollectionChanged -= _sourceHandler;
        _source = null;
        _sourceHandler = null;
    }

    static void MapTemplate(CollectionViewHandler handler, CollectionView view)
    {
        var realized = handler._realized.Keys.Concat(handler._pendingContainers.Keys).Distinct().ToArray();
        foreach (var container in realized)
        {
            var index = handler.PlatformView.IndexFromContainer(container);
            handler.Realize(container, index);
        }
    }

    void ResetItems(IEnumerable? source, bool reconcileSelection = false)
    {
        var values = source?.Cast<object?>().ToArray() ?? [];
        CancelPendingScroll(PlatformView);
        _selectionUpdateDepth++;
        try
        {
            ClearRealized();
            PlatformView.Items.Clear();
            _items.Clear();
            foreach (var value in values)
                InsertItem(_items.Count, value);
            if (reconcileSelection)
                ReconcileSelection();
            ApplySelection();
        }
        finally
        {
            FinishSelectionUpdate();
        }
    }

    void InsertItem(int index, object? value)
    {
        var entry = new Entry(++_nextId, value);
        _items.Insert(index, entry);
        PlatformView.Items.Insert(index, entry.Id);
    }

    void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs args, int version, IDispatcher dispatcher)
    {
        var action = args.Action;
        var oldIndex = args.OldStartingIndex;
        var newIndex = args.NewStartingIndex;
        var oldCount = args.OldItems?.Count ?? 0;
        var newItems = args.NewItems?.Cast<object?>().ToArray() ?? [];
        var reset = action == NotifyCollectionChangedAction.Reset
            ? (sender as IEnumerable)?.Cast<object?>().ToArray() ?? []
            : null;

        void Apply()
        {
            if (version != _sourceVersion || !ReferenceEquals(sender, _source))
                return;
            if (reset is not null)
            {
                ResetItems(reset, reconcileSelection: true);
                return;
            }
            _selectionUpdateDepth++;
            try
            {
                switch (action)
                {
                    case NotifyCollectionChangedAction.Add:
                        for (var i = 0; i < newItems.Length; i++)
                            InsertItem(newIndex + i, newItems[i]);
                        break;
                    case NotifyCollectionChangedAction.Remove:
                    case NotifyCollectionChangedAction.Replace:
                        for (var i = 0; i < oldCount; i++)
                        {
                            _items.RemoveAt(oldIndex);
                            PlatformView.Items.RemoveAt(oldIndex);
                        }
                        if (action == NotifyCollectionChangedAction.Replace)
                            for (var i = 0; i < newItems.Length; i++)
                                InsertItem(newIndex + i, newItems[i]);
                        break;
                    case NotifyCollectionChangedAction.Move:
                        var moved = _items.GetRange(oldIndex, oldCount);
                        for (var i = 0; i < oldCount; i++)
                        {
                            _items.RemoveAt(oldIndex);
                            PlatformView.Items.RemoveAt(oldIndex);
                        }
                        for (var i = 0; i < moved.Count; i++)
                        {
                            _items.Insert(newIndex + i, moved[i]);
                            PlatformView.Items.Insert(newIndex + i, moved[i].Id);
                        }
                        break;
                }
                if (action is NotifyCollectionChangedAction.Remove or NotifyCollectionChangedAction.Replace)
                    ReconcileSelection();
                ApplySelection();
            }
            finally
            {
                FinishSelectionUpdate();
            }
        }

        _updates.Enqueue(dispatcher, Apply);
    }

    void OnContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.InRecycleQueue)
            ClearContainer(args.ItemContainer);
        else if (args.Phase == 0)
            Realize(args.ItemContainer, args.ItemIndex);
    }

    void Realize(SelectorItem container, int index)
    {
        ClearContainer(container);
        if (index < 0 || index >= _items.Count)
            return;
        if (container.ContentTemplateRoot is null)
        {
            EventHandler<object> layout = (_, _) => TryRealizePending(container);
            _pendingContainers.Add(container, new PendingContainer(_items[index].Id, layout));
            container.Loaded += OnPendingContainerLoaded;
            container.Unloaded += OnPendingContainerUnloaded;
            container.LayoutUpdated += layout;
            return;
        }
        if (container.ContentTemplateRoot is not ContentControl host)
            throw new InvalidOperationException("The UWP CollectionView item template has an unexpected root.");
        var item = _items[index].Value;
        var template = VirtualView.ItemTemplate;
        if (template is Microsoft.Maui.Controls.DataTemplateSelector selector)
            template = selector.SelectTemplate(item, VirtualView)
                ?? throw new InvalidOperationException("CollectionView DataTemplateSelector returned null.");
        if (template is null)
        {
            host.Content = new TextBlock { Text = item?.ToString() ?? string.Empty };
            _realized.Add(container, null);
            return;
        }
        if (template.CreateContent() is not MauiView child)
            throw new InvalidOperationException("CollectionView ItemTemplate must create a MAUI View.");
        if (child.Parent is not null || child.Handler is not null)
            throw new InvalidOperationException("CollectionView ItemTemplate must create a new, unattached view.");
        child.BindingContext = item;
        VirtualView.AddLogicalChild(child);
        try
        {
            host.Content = child.ToPlatform(MauiContext!);
            _realized.Add(container, child);
        }
        catch
        {
            VirtualView.RemoveLogicalChild(child);
            child.DisconnectHandlers();
            throw;
        }
    }

    void ClearContainer(SelectorItem container)
    {
        RemovePendingContainer(container);
        if (container.ContentTemplateRoot is ContentControl host)
            host.Content = null;
        if (!_realized.Remove(container, out var child) || child is null)
            return;
        VirtualView.RemoveLogicalChild(child);
        child.DisconnectHandlers();
        child.BindingContext = null;
    }

    void ClearRealized()
    {
        foreach (var container in _realized.Keys.Concat(_pendingContainers.Keys).Distinct().ToArray())
            ClearContainer(container);
    }

    void OnPendingContainerLoaded(object sender, RoutedEventArgs args) =>
        TryRealizePending((SelectorItem)sender);

    void OnPendingContainerUnloaded(object sender, RoutedEventArgs args) =>
        RemovePendingContainer((SelectorItem)sender);

    void TryRealizePending(SelectorItem container)
    {
        if (!_pendingContainers.TryGetValue(container, out var pending) ||
            container.ContentTemplateRoot is null)
            return;
        var index = _items.FindIndex(item => item.Id == pending.Id);
        Realize(container, index);
    }

    void RemovePendingContainer(SelectorItem container)
    {
        if (!_pendingContainers.Remove(container, out var pending))
            return;
        container.Loaded -= OnPendingContainerLoaded;
        container.Unloaded -= OnPendingContainerUnloaded;
        container.LayoutUpdated -= pending.LayoutUpdated;
    }

    static void MapSelection(CollectionViewHandler handler, CollectionView view)
    {
        if (handler._selectionUpdateDepth > 0)
        {
            handler._selectionDirty = true;
            return;
        }
        handler._selectionUpdateDepth++;
        try
        {
            handler.ApplySelection();
        }
        finally
        {
            handler.FinishSelectionUpdate();
        }
    }

    void ApplySelection()
    {
        var nativeMode = VirtualView.SelectionMode switch
        {
            Microsoft.Maui.Controls.SelectionMode.None => NativeSelectionMode.None,
            Microsoft.Maui.Controls.SelectionMode.Single => NativeSelectionMode.Single,
            Microsoft.Maui.Controls.SelectionMode.Multiple => NativeSelectionMode.Multiple,
            _ => throw new ArgumentOutOfRangeException(nameof(VirtualView.SelectionMode)),
        };
        if (PlatformView.SelectionMode != nativeMode)
            PlatformView.SelectionMode = nativeMode;
        if (VirtualView.SelectionMode == Microsoft.Maui.Controls.SelectionMode.Single)
        {
            var entry = VirtualView.SelectedItem is null ? null :
                _items.FirstOrDefault(e => Equals(e.Value, VirtualView.SelectedItem));
            PlatformView.SelectedItem = entry?.Id;
        }

        else if (VirtualView.SelectionMode == Microsoft.Maui.Controls.SelectionMode.Multiple)
        {
            var desired = _items.Where(entry => VirtualView.SelectedItems.Contains(entry.Value!))
                .Select(entry => entry.Id).ToHashSet();
            if (PlatformView.SelectedItems.Count == desired.Count &&
                PlatformView.SelectedItems.Cast<object>().All(item => item is long id && desired.Contains(id)))
                return;
            PlatformView.SelectedItems.Clear();
            foreach (var entry in _items)
                if (desired.Contains(entry.Id))
                    PlatformView.SelectedItems.Add(entry.Id);
        }
    }

    void ReconcileSelection()
    {
        if (VirtualView.SelectionMode == Microsoft.Maui.Controls.SelectionMode.Single &&
            VirtualView.SelectedItem is { } selected && !_items.Any(item => Equals(item.Value, selected)))
            VirtualView.SelectedItem = null;
        else if (VirtualView.SelectionMode == Microsoft.Maui.Controls.SelectionMode.Multiple)
        {
            var remaining = VirtualView.SelectedItems
                .Where(selected => _items.Any(item => Equals(item.Value, selected))).ToList();
            if (remaining.Count != VirtualView.SelectedItems.Count)
                VirtualView.UpdateSelectedItems(remaining);
        }
    }

    void OnSelectionChanged(object sender, global::Windows.UI.Xaml.Controls.SelectionChangedEventArgs args)
    {
        if (_selectionUpdateDepth > 0)
            return;
        _selectionUpdateDepth++;
        try
        {
            if (VirtualView.SelectionMode == Microsoft.Maui.Controls.SelectionMode.Single)
                VirtualView.SelectedItem = FindValue(PlatformView.SelectedItem);
            else if (VirtualView.SelectionMode == Microsoft.Maui.Controls.SelectionMode.Multiple)
                VirtualView.UpdateSelectedItems(PlatformView.SelectedItems.Cast<object>()
                    .Select(FindValue).Where(value => value is not null).Cast<object>().ToList());
        }
        finally
        {
            FinishSelectionUpdate();
        }
    }

    void FinishSelectionUpdate()
    {
        if (--_selectionUpdateDepth > 0)
            return;
        if (!_selectionDirty)
            return;
        _selectionDirty = false;
        if (((IElementHandler)this).VirtualView is CollectionView view &&
            ((IElementHandler)this).PlatformView is NativeListView)
            MapSelection(this, view);
    }

    object? FindValue(object? id) =>
        id is long value ? _items.FirstOrDefault(entry => entry.Id == value)?.Value : null;

    void OnLoaded(object sender, RoutedEventArgs args)
    {
        if (!EnsureScrollViewer() && !_waitingForScroller)
        {
            _waitingForScroller = true;
            PlatformView.LayoutUpdated += OnFindScrollViewer;
        }
    }

    void OnUnloaded(object sender, RoutedEventArgs args)
    {
        CancelPendingScroll(PlatformView);
        DetachScrollViewer(PlatformView);
    }

    void OnFindScrollViewer(object? sender, object args)
    {
        if (!EnsureScrollViewer())
            return;
        PlatformView.LayoutUpdated -= OnFindScrollViewer;
        _waitingForScroller = false;
    }

    bool EnsureScrollViewer()
    {
        if (_scroller is not null)
            return true;
        _scroller = FindScrollViewer(PlatformView);
        if (_scroller is null)
            return false;
        _lastHorizontalOffset = _scroller.HorizontalOffset;
        _lastVerticalOffset = _scroller.VerticalOffset;
        _scroller.ViewChanged += OnViewChanged;
        return true;
    }

    void DetachScrollViewer(NativeListView platformView)
    {
        if (_waitingForScroller)
            platformView.LayoutUpdated -= OnFindScrollViewer;
        _waitingForScroller = false;
        if (_scroller is not null)
            _scroller.ViewChanged -= OnViewChanged;
        _scroller = null;
    }

    static ScrollViewer? FindScrollViewer(DependencyObject node)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            if (child is ScrollViewer scrollViewer)
                return scrollViewer;
            if (FindScrollViewer(child) is { } nested)
                return nested;
        }
        return null;
    }

    void OnViewChanged(object? sender, ScrollViewerViewChangedEventArgs args)
    {
        if (_scroller is null)
            return;
        var panel = PlatformView.ItemsPanelRoot as ItemsStackPanel;
        var first = panel?.FirstVisibleIndex ?? -1;
        var last = panel?.LastVisibleIndex ?? -1;
        var center = -1;
        var centerDistance = double.PositiveInfinity;
        for (var index = first; index >= 0 && index <= last; index++)
        {
            if (PlatformView.ContainerFromIndex(index) is not FrameworkElement item)
                continue;
            var top = item.TransformToVisual(_scroller).TransformPoint(new global::Windows.Foundation.Point(0, 0)).Y;
            var distance = Math.Abs(top + item.ActualHeight / 2 - _scroller.ViewportHeight / 2);
            if (distance < centerDistance)
            {
                center = index;
                centerDistance = distance;
            }
        }
        VirtualView.SendScrolled(new ItemsViewScrolledEventArgs
        {
            HorizontalOffset = _scroller.HorizontalOffset,
            VerticalOffset = _scroller.VerticalOffset,
            HorizontalDelta = _scroller.HorizontalOffset - _lastHorizontalOffset,
            VerticalDelta = _scroller.VerticalOffset - _lastVerticalOffset,
            FirstVisibleItemIndex = first,
            LastVisibleItemIndex = last,
            CenterItemIndex = center,
        });
        _lastHorizontalOffset = _scroller.HorizontalOffset;
        _lastVerticalOffset = _scroller.VerticalOffset;
    }

    void OnScrollToRequested(object? sender, ScrollToRequestEventArgs args)
    {
        if ((args.Mode == ScrollToMode.Element && args.Group is not null) ||
            (args.Mode == ScrollToMode.Position && args.GroupIndex >= 0))
            throw new NotSupportedException("UWP CollectionView does not support grouped scrolling.");
        var index = args.Mode == ScrollToMode.Position
            ? args.Index
            : _items.FindIndex(item => Equals(item.Value, args.Item));
        if (index < 0 || index >= _items.Count)
            throw new ArgumentOutOfRangeException(nameof(args), "The requested CollectionView item was not found.");
        CancelPendingScroll(PlatformView);
        EnsureScrollViewer();
        if (PlatformView.ContainerFromIndex(index) is FrameworkElement container && _scroller is not null)
        {
            AlignItem(container, args.ScrollToPosition, args.IsAnimated);
            return;
        }
        if (!args.IsAnimated)
            throw new NotSupportedException("UWP CollectionView cannot scroll without animation to an unrealized item.");
        if (args.ScrollToPosition is ScrollToPosition.Center or ScrollToPosition.End)
        {
            _pendingScroll = new PendingScroll(_items[index].Id, args.ScrollToPosition, args.IsAnimated);
            PlatformView.LayoutUpdated += OnPendingScrollLayout;
        }
        PlatformView.ScrollIntoView(_items[index].Id, args.ScrollToPosition == ScrollToPosition.Start
            ? ScrollIntoViewAlignment.Leading : ScrollIntoViewAlignment.Default);
    }

    void OnPendingScrollLayout(object? sender, object args)
    {
        if (_pendingScroll is not { } pending)
            return;
        var index = _items.FindIndex(entry => entry.Id == pending.Id);
        if (index < 0)
        {
            CancelPendingScroll(PlatformView);
            return;
        }
        EnsureScrollViewer();
        if (_scroller is null || PlatformView.ContainerFromIndex(index) is not FrameworkElement container)
            return;
        CancelPendingScroll(PlatformView);
        AlignItem(container, pending.Position, pending.Animated);
    }

    void CancelPendingScroll(NativeListView platformView)
    {
        if (_pendingScroll is null)
            return;
        platformView.LayoutUpdated -= OnPendingScrollLayout;
        _pendingScroll = null;
    }

    void AlignItem(FrameworkElement container, ScrollToPosition position, bool animated)
    {
        var scroller = _scroller ?? throw new InvalidOperationException("CollectionView scroll viewer is unavailable.");
        var top = container.TransformToVisual(scroller).TransformPoint(new global::Windows.Foundation.Point(0, 0)).Y;
        var relativeOffset = position switch
        {
            ScrollToPosition.Start => top,
            ScrollToPosition.Center => top - (scroller.ViewportHeight - container.ActualHeight) / 2,
            ScrollToPosition.End => top - (scroller.ViewportHeight - container.ActualHeight),
            ScrollToPosition.MakeVisible when top < 0 => top,
            ScrollToPosition.MakeVisible when top + container.ActualHeight > scroller.ViewportHeight =>
                top + container.ActualHeight - scroller.ViewportHeight,
            ScrollToPosition.MakeVisible => 0,
            _ => throw new ArgumentOutOfRangeException(nameof(position)),
        };
        if (Math.Abs(relativeOffset) > 0.01)
            scroller.ChangeView(null, Math.Clamp(scroller.VerticalOffset + relativeOffset, 0, scroller.ScrollableHeight),
                null, disableAnimation: !animated);
    }
}
