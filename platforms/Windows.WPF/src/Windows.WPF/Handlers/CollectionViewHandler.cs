using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Microsoft.Maui.Handlers;
using Microsoft.Maui.Platforms.Windows.WPF;
using View = Microsoft.Maui.Controls.View;
using WBorder = System.Windows.Controls.Border;
using WGrid = System.Windows.Controls.Grid;
using WListBox = System.Windows.Controls.ListBox;
using WScrollViewer = System.Windows.Controls.ScrollViewer;

namespace Microsoft.Maui.Handlers.WPF
{
	public partial class CollectionViewHandler : WPFViewHandler<Microsoft.Maui.Controls.CollectionView, FrameworkElement>
	{
		MauiCollectionListBox? _listBox;
		WGrid? _rootGrid;
		TextBlock? _emptyView;
		INotifyCollectionChanged? _observedSource;
		Microsoft.Maui.Controls.BindableObject? _observedItemsLayout;
		bool _usesGridPanel;
		readonly HashSet<INotifyCollectionChanged> _observedGroups = new(ReferenceEqualityComparer.Instance);
		int _sourceVersion;

		public static readonly PropertyMapper<Microsoft.Maui.Controls.CollectionView, CollectionViewHandler> Mapper =
			new(ViewMapper)
			{
				[nameof(Microsoft.Maui.Controls.ItemsView.ItemsSource)] = MapItemsSource,
				[nameof(Microsoft.Maui.Controls.ItemsView.ItemTemplate)] = MapTemplates,
				[nameof(Microsoft.Maui.Controls.GroupableItemsView.IsGrouped)] = MapTemplates,
				[nameof(Microsoft.Maui.Controls.GroupableItemsView.GroupHeaderTemplate)] = MapTemplates,
				[nameof(Microsoft.Maui.Controls.GroupableItemsView.GroupFooterTemplate)] = MapTemplates,
				[nameof(Microsoft.Maui.Controls.SelectableItemsView.SelectedItem)] = MapSelectedItem,
				[nameof(Microsoft.Maui.Controls.SelectableItemsView.SelectionMode)] = MapSelectionMode,
				[nameof(Microsoft.Maui.Controls.ItemsView.EmptyView)] = MapEmptyView,
				[nameof(Microsoft.Maui.Controls.StructuredItemsView.ItemsLayout)] = MapItemsLayout,
			};

		public static readonly CommandMapper<Microsoft.Maui.Controls.CollectionView, CollectionViewHandler> CommandMapper = new(ViewCommandMapper);

		public CollectionViewHandler() : base(Mapper, CommandMapper) { }

		protected override FrameworkElement CreatePlatformView()
		{
			_usesGridPanel = false;
			_rootGrid = new WGrid();
			_listBox = new MauiCollectionListBox
			{
				HorizontalContentAlignment = System.Windows.HorizontalAlignment.Stretch,
				BorderThickness = new System.Windows.Thickness(0),
				Background = System.Windows.Media.Brushes.Transparent,
			};
			ScrollViewer.SetVerticalScrollBarVisibility(_listBox, System.Windows.Controls.ScrollBarVisibility.Auto);
			ScrollViewer.SetHorizontalScrollBarVisibility(_listBox, System.Windows.Controls.ScrollBarVisibility.Disabled);
			// Use device-independent pixel offsets without disabling item virtualization.
			VirtualizingPanel.SetScrollUnit(_listBox, ScrollUnit.Pixel);

			_listBox.SelectionChanged += OnSelectionChanged;

			_emptyView = new TextBlock
			{
				Text = "No items",
				HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
				VerticalAlignment = System.Windows.VerticalAlignment.Center,
				Foreground = System.Windows.Media.Brushes.Gray,
				FontSize = 16,
				Visibility = System.Windows.Visibility.Collapsed,
			};

			_rootGrid.Children.Add(_listBox);
			_rootGrid.Children.Add(_emptyView);

			return _rootGrid;
		}

		bool _processingSelection;

		void OnSelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
		{
			if (VirtualView == null || _listBox == null) return;
			var newlySelectedViews = _listBox.GetNewlySelectedMauiViews();
			if (_processingSelection) return;

			// Fire TapGesture for newly selected items (enables UIAutomation navigation)
			foreach (var mauiView in newlySelectedViews)
				FireTapGestures(mauiView);

			if (VirtualView.SelectionMode == Microsoft.Maui.Controls.SelectionMode.None)
			{
				_processingSelection = true;
				_listBox.UnselectAll();
				_processingSelection = false;
				return;
			}

			if (VirtualView.SelectionMode == Microsoft.Maui.Controls.SelectionMode.Single)
			{
				var selectedItem = GetMauiItem(_listBox.SelectedItem);
				if (_listBox.SelectedItem is GroupedItem && selectedItem == null)
				{
					_processingSelection = true;
					_listBox.SelectedItem = GetPlatformItem(_listBox, VirtualView.SelectedItem);
					_processingSelection = false;
					return;
				}

				VirtualView.SelectedItem = selectedItem;
			}
			else if (VirtualView.SelectionMode == Microsoft.Maui.Controls.SelectionMode.Multiple)
			{
				var nonItems = _listBox.SelectedItems
					.OfType<GroupedItem>()
					.Where(item => item.Kind != GroupedItemKind.Item)
					.ToArray();
				if (nonItems.Length > 0)
				{
					var previousItems = VirtualView.SelectedItems
						.Select(item => GetPlatformItem(_listBox, item))
						.OfType<object>()
						.ToArray();
					_processingSelection = true;
					foreach (var item in nonItems)
						_listBox.SelectedItems.Remove(item);
					if (_listBox.SelectedItems.Count == 0)
					{
						foreach (var item in previousItems)
							_listBox.SelectedItems.Add(item);
					}
					_processingSelection = false;
				}

				var selected = new List<object>();
				foreach (var item in _listBox.SelectedItems)
				{
					if (GetMauiItem(item) is object selectedItem)
						selected.Add(selectedItem);
				}
				VirtualView.SelectedItems = selected;
			}
		}

		static object? GetMauiItem(object? platformItem)
			=> platformItem is GroupedItem groupedItem
				? groupedItem.Kind == GroupedItemKind.Item ? groupedItem.Data : null
				: platformItem;

		static object? GetPlatformItem(MauiCollectionListBox listBox, object? mauiItem)
		{
			if (!listBox.IsGrouped || mauiItem == null)
				return mauiItem;

			return listBox.Items
				.OfType<GroupedItem>()
				.FirstOrDefault(item => item.Kind == GroupedItemKind.Item && ReferenceEquals(item.Data, mauiItem))
				?? listBox.Items
					.OfType<GroupedItem>()
					.FirstOrDefault(item => item.Kind == GroupedItemKind.Item && Equals(item.Data, mauiItem));
		}

		static void FireTapGestures(View mauiView)
		{
			foreach (var recognizer in mauiView.GestureRecognizers)
			{
				if (recognizer is not Microsoft.Maui.Controls.TapGestureRecognizer tap) continue;

#if NET10_0
				if (tap.Command != null && tap.Command.CanExecute(tap.CommandParameter))
				{
					tap.Command.Execute(tap.CommandParameter);
					return;
				}

				var sendTapped = typeof(Microsoft.Maui.Controls.TapGestureRecognizer).GetMethod(
					"SendTapped",
					System.Reflection.BindingFlags.Instance |
					System.Reflection.BindingFlags.Public |
					System.Reflection.BindingFlags.NonPublic);
				if (sendTapped != null)
				{
					var ps = sendTapped.GetParameters();
					if (ps.Length == 1) sendTapped.Invoke(tap, new object?[] { mauiView });
					else if (ps.Length == 2) sendTapped.Invoke(tap, new object?[] { mauiView, null });
				}
#else
				tap.SendTapped(mauiView);
#endif
				return;
			}

			// Check child layout views for gestures
			if (mauiView is Microsoft.Maui.Controls.Layout layout)
			{
				foreach (var child in layout)
				{
					if (child is View childView)
					{
						FireTapGestures(childView);
						return;
					}
				}
			}
		}

		static void MapItemsSource(CollectionViewHandler handler, Microsoft.Maui.Controls.CollectionView view)
		{
			if (handler._listBox == null) return;

			handler.UnsubscribeCollections();
			handler._observedSource = view.ItemsSource as INotifyCollectionChanged;
			if (handler._observedSource != null)
				handler._observedSource.CollectionChanged += handler.OnSourceCollectionChanged;
			handler.PopulateItems(view, updateGroupSubscriptions: true);
		}

		void UnsubscribeCollections()
		{
			_sourceVersion++;
			if (_observedSource != null)
				_observedSource.CollectionChanged -= OnSourceCollectionChanged;
			_observedSource = null;
			foreach (var group in _observedGroups)
				group.CollectionChanged -= OnGroupCollectionChanged;
			_observedGroups.Clear();
		}

		void UpdateGroupSubscriptions(IEnumerable? source)
		{
			var groups = new HashSet<INotifyCollectionChanged>(ReferenceEqualityComparer.Instance);
			if (source != null)
			{
				foreach (var group in source)
				{
					if (group is INotifyCollectionChanged observable && !ReferenceEquals(observable, _observedSource))
						groups.Add(observable);
				}
			}

			foreach (var group in _observedGroups)
			{
				if (!groups.Contains(group))
					group.CollectionChanged -= OnGroupCollectionChanged;
			}
			foreach (var group in groups)
			{
				if (!_observedGroups.Contains(group))
					group.CollectionChanged += OnGroupCollectionChanged;
			}
			_observedGroups.Clear();
			_observedGroups.UnionWith(groups);
		}

		void OnSourceCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
			=> OnCollectionChanged(sender, isGroup: false);

		void OnGroupCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
			=> OnCollectionChanged(sender, isGroup: true);

		void OnCollectionChanged(object? sender, bool isGroup)
		{
			if (_listBox == null) return;
			var version = _sourceVersion;
			void Update()
			{
				// A queued notification must not revive an old source after replacement or disconnect.
				if (version != _sourceVersion || ((IElementHandler)this).VirtualView == null ||
					(isGroup ? sender is not INotifyCollectionChanged group || !_observedGroups.Contains(group)
						: !ReferenceEquals(sender, _observedSource)))
					return;

				if (VirtualView.IsGrouped)
				{
					PopulateItems(VirtualView, updateGroupSubscriptions: !isGroup);
				}
				else
				{
					// WPF tracks flat items itself; only visibility needs updating.
					UpdateEmptyView();
				}
			}

			if (_listBox.Dispatcher.CheckAccess())
				Update();
			else
				_listBox.Dispatcher.InvokeAsync(Update);
		}

		void PopulateItems(Microsoft.Maui.Controls.CollectionView view, bool updateGroupSubscriptions)
		{
			if (_listBox == null) return;

			UpdateTemplates(_listBox, view);

			var groups = view.IsGrouped && view.ItemsSource is IEnumerable source
				? source.Cast<object>().ToArray()
				: null;
			if (updateGroupSubscriptions)
				UpdateGroupSubscriptions(groups);

			if (groups != null)
			{
				// Flatten groups into a single list with header/footer markers
				var flat = new List<GroupedItem>();
				foreach (var group in groups)
				{
					flat.Add(new GroupedItem(group, GroupedItemKind.Header));
					if (group is IEnumerable children)
					{
						foreach (var child in children)
							flat.Add(new GroupedItem(child, GroupedItemKind.Item));
					}
					if (view.GroupFooterTemplate != null)
						flat.Add(new GroupedItem(group, GroupedItemKind.Footer));
				}
				_listBox.ClearMauiViews();
				_listBox.ItemsSource = flat;
			}
			else
			{
				if (!ReferenceEquals(_listBox.ItemsSource, view.ItemsSource))
					_listBox.ClearMauiViews();
				_listBox.ItemsSource = view.ItemsSource as IEnumerable;
			}

			UpdateEmptyView();
		}

		static object UnwrapGroupedItem(object item) => item is GroupedItem gi ? gi.Data : item;

		static void MapTemplates(CollectionViewHandler handler, Microsoft.Maui.Controls.CollectionView view)
		{
			if (handler._listBox is not { } list) return;
			var groupingChanged = list.IsGrouped != view.IsGrouped;
			var footerShapeChanged = view.IsGrouped &&
				(list.MauiGroupFooterTemplate == null) != (view.GroupFooterTemplate == null);
			var wasProcessingSelection = handler._processingSelection;
			handler._processingSelection = true;
			try
			{
				if (!groupingChanged && !footerShapeChanged)
				{
					UpdateTemplates(list, view);
					list.RefreshMauiViews();
					return;
				}

				// When only the footer shape changes, UpdateGroupFooters() reuses the exact same
				// GroupedItem instances for retained entries, so matching by reference preserves
				// the precise selected occurrence (important when duplicate-valued items exist).
				// When IsGrouped itself flips, the wrapper shape changes (raw items <-> GroupedItem)
				// so no pre-rebuild reference can ever match post-rebuild items; fall back to
				// matching on the unwrapped underlying data instead.
				var selectedItems = list.SelectedItems.Cast<object>().ToArray();
				var selectedData = groupingChanged ? selectedItems.Select(UnwrapGroupedItem).ToArray() : null;
				var groupedItems = !groupingChanged
					? UpdateGroupFooters(list.Items.Cast<GroupedItem>(), view.GroupFooterTemplate != null)
					: null;
				list.ItemsSource = null;
				list.ClearMauiViews();
				if (groupingChanged)
					MapItemsSource(handler, view);
				else
				{
					UpdateTemplates(list, view);
					list.ItemsSource = groupedItems;
					handler.UpdateEmptyView();
				}
				if (view.SelectionMode == Microsoft.Maui.Controls.SelectionMode.Single)
				{
					if (groupingChanged)
					{
						if (selectedData!.Length > 0)
						{
							var match = list.Items.Cast<object>().FirstOrDefault(i => Equals(UnwrapGroupedItem(i), selectedData[0]));
							if (match != null)
								list.SelectedItem = match;
						}
					}
					else if (selectedItems.Length > 0 && list.Items.Contains(selectedItems[0]))
						list.SelectedItem = selectedItems[0];
				}
				else if (view.SelectionMode == Microsoft.Maui.Controls.SelectionMode.Multiple)
				{
					if (groupingChanged)
					{
						foreach (var item in list.Items.Cast<object>())
							if (selectedData!.Contains(UnwrapGroupedItem(item)))
								list.SelectedItems.Add(item);
					}
					else
					{
						foreach (var item in selectedItems)
							if (list.Items.Contains(item))
								list.SelectedItems.Add(item);
					}
				}
			}
			finally
			{
				handler._processingSelection = wasProcessingSelection;
			}
		}

		static void UpdateTemplates(MauiCollectionListBox list, Microsoft.Maui.Controls.CollectionView view)
		{
			list.MauiTemplate = view.ItemTemplate;
			list.MauiGroupHeaderTemplate = view.GroupHeaderTemplate;
			list.MauiGroupFooterTemplate = view.GroupFooterTemplate;
			list.IsGrouped = view.IsGrouped;
			list.MauiCollectionView = view;
		}

		static List<GroupedItem> UpdateGroupFooters(IEnumerable<GroupedItem> items, bool includeFooters)
		{
			var result = new List<GroupedItem>();
			GroupedItem? header = null;
			foreach (var item in items)
			{
				if (item.Kind == GroupedItemKind.Footer)
					continue;
				if (item.Kind == GroupedItemKind.Header)
				{
					if (includeFooters && header != null)
						result.Add(new GroupedItem(header.Data, GroupedItemKind.Footer));
					header = item;
				}
				result.Add(item);
			}
			if (includeFooters && header != null)
				result.Add(new GroupedItem(header.Data, GroupedItemKind.Footer));
			return result;
		}

		void UpdateEmptyView()
		{
			if (_listBox == null || _emptyView == null || VirtualView == null) return;

			bool hasItems = false;
			if (_listBox.ItemsSource is IEnumerable items)
			{
				var enumerator = items.GetEnumerator();
				hasItems = enumerator.MoveNext();
				(enumerator as IDisposable)?.Dispose();
			}

			_emptyView.Visibility = hasItems ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;
			_listBox.Visibility = hasItems ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;

			if (!hasItems && VirtualView.EmptyView is string s)
				_emptyView.Text = s;
			else if (!hasItems && VirtualView.EmptyView is View emptyMauiView)
				_emptyView.Text = emptyMauiView.ToString() ?? "No items";
		}

		static void MapSelectedItem(CollectionViewHandler handler, Microsoft.Maui.Controls.CollectionView view)
		{
			if (handler._listBox == null) return;
			// Native selection already identifies the occurrence; mapping its data back
			// to the first matching wrapper would move selection between duplicate items.
			if (ReferenceEquals(GetMauiItem(handler._listBox.SelectedItem), view.SelectedItem))
				return;
			var selectedItem = GetPlatformItem(handler._listBox, view.SelectedItem);
			if (handler._listBox.SelectedItem != selectedItem)
				handler._listBox.SelectedItem = selectedItem;
		}

		static void MapSelectionMode(CollectionViewHandler handler, Microsoft.Maui.Controls.CollectionView view)
		{
			if (handler._listBox == null) return;
			handler._listBox.SelectionMode = view.SelectionMode switch
			{
				Microsoft.Maui.Controls.SelectionMode.None => System.Windows.Controls.SelectionMode.Single,
				Microsoft.Maui.Controls.SelectionMode.Single => System.Windows.Controls.SelectionMode.Single,
				Microsoft.Maui.Controls.SelectionMode.Multiple => System.Windows.Controls.SelectionMode.Extended,
				_ => System.Windows.Controls.SelectionMode.Single,
			};
		}

		static void MapEmptyView(CollectionViewHandler handler, Microsoft.Maui.Controls.CollectionView view)
		{
			handler.UpdateEmptyView();
		}

		static void MapItemsLayout(CollectionViewHandler handler, Microsoft.Maui.Controls.CollectionView view)
		{
			if (handler._listBox == null) return;
			var observedLayout = view.ItemsLayout as Microsoft.Maui.Controls.GridItemsLayout;
			if (!ReferenceEquals(handler._observedItemsLayout, observedLayout))
			{
				if (handler._observedItemsLayout != null)
					handler._observedItemsLayout.PropertyChanged -= handler.OnItemsLayoutPropertyChanged;
				handler._observedItemsLayout = observedLayout;
				if (handler._observedItemsLayout != null)
					handler._observedItemsLayout.PropertyChanged += handler.OnItemsLayoutPropertyChanged;
			}

			if (view.ItemsLayout is Microsoft.Maui.Controls.GridItemsLayout gridLayout)
			{
				handler._listBox.SetValue(MauiGridItemsPanel.SpanProperty, Math.Max(1, gridLayout.Span));
				handler._listBox.SetValue(MauiGridItemsPanel.HorizontalSpacingProperty,
					NormalizeGridSpacing(gridLayout.HorizontalItemSpacing, nameof(gridLayout.HorizontalItemSpacing)));
				handler._listBox.SetValue(MauiGridItemsPanel.VerticalSpacingProperty,
					NormalizeGridSpacing(gridLayout.VerticalItemSpacing, nameof(gridLayout.VerticalItemSpacing)));
				var horizontal = gridLayout.Orientation == Microsoft.Maui.Controls.ItemsLayoutOrientation.Horizontal;
				handler._listBox.SetValue(MauiGridItemsPanel.OrientationProperty,
					horizontal ? System.Windows.Controls.Orientation.Horizontal : System.Windows.Controls.Orientation.Vertical);
				// A horizontal grid scrolls sideways, so the scroll axes swap.
				ScrollViewer.SetVerticalScrollBarVisibility(handler._listBox,
					horizontal ? System.Windows.Controls.ScrollBarVisibility.Disabled : System.Windows.Controls.ScrollBarVisibility.Auto);
				ScrollViewer.SetHorizontalScrollBarVisibility(handler._listBox,
					horizontal ? System.Windows.Controls.ScrollBarVisibility.Auto : System.Windows.Controls.ScrollBarVisibility.Disabled);
				handler._listBox.PreviewMouseWheel -= OnHorizontalGridMouseWheel;
				if (horizontal)
				{
					handler._listBox.PreviewMouseWheel += OnHorizontalGridMouseWheel;
					handler._listBox.SetValue(IsHorizontalGridProperty, true);
				}
				else
					handler._listBox.ClearValue(IsHorizontalGridProperty);
				if (!handler._usesGridPanel)
				{
					var panel = new FrameworkElementFactory(typeof(MauiGridItemsPanel));
					foreach (var property in new[]
					{
						MauiGridItemsPanel.SpanProperty,
						MauiGridItemsPanel.HorizontalSpacingProperty,
						MauiGridItemsPanel.VerticalSpacingProperty,
						MauiGridItemsPanel.OrientationProperty,
					})
						panel.SetBinding(property, new System.Windows.Data.Binding
						{
							Path = new PropertyPath("(0)", property),
							RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(MauiCollectionListBox), 1),
						});
					handler._listBox.ItemsPanel = new ItemsPanelTemplate(panel);
					handler._usesGridPanel = true;
				}
			}
			else if (handler._usesGridPanel)
			{
				// Default: vertical stack
				handler._listBox.ItemsPanel = new System.Windows.Controls.ItemsPanelTemplate(
					new System.Windows.FrameworkElementFactory(typeof(System.Windows.Controls.VirtualizingStackPanel)));
				handler._usesGridPanel = false;
				handler._listBox.PreviewMouseWheel -= OnHorizontalGridMouseWheel;
				handler._listBox.ClearValue(IsHorizontalGridProperty);
				ScrollViewer.SetVerticalScrollBarVisibility(handler._listBox, System.Windows.Controls.ScrollBarVisibility.Auto);
				ScrollViewer.SetHorizontalScrollBarVisibility(handler._listBox, System.Windows.Controls.ScrollBarVisibility.Disabled);
			}
		}

		static double NormalizeGridSpacing(double spacing, string property)
		{
			if (double.IsFinite(spacing) && spacing >= 0)
				return spacing;
			System.Diagnostics.Trace.TraceWarning("[CollectionView] Ignoring invalid {0}: {1}; using zero spacing.", property, spacing);
			return 0;
		}

		void OnItemsLayoutPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
		{
			if (ReferenceEquals(sender, _observedItemsLayout) && e.PropertyName is
				nameof(Microsoft.Maui.Controls.GridItemsLayout.Span) or
				nameof(Microsoft.Maui.Controls.GridItemsLayout.HorizontalItemSpacing) or
				nameof(Microsoft.Maui.Controls.GridItemsLayout.VerticalItemSpacing))
				MapItemsLayout(this, VirtualView);
		}

		Action<ApplicationModel.AppTheme>? _themeChangedHandler;

		protected override void ConnectHandler(FrameworkElement platformView)
		{
			base.ConnectHandler(platformView);
			_themeChangedHandler = _ => PlatformView?.Dispatcher.InvokeAsync(RefreshItems);
			ThemeManager.ThemeChanged += _themeChangedHandler;
			VirtualView.ScrollToRequested += OnScrollToRequested;
		}

		void OnScrollToRequested(object? sender, Microsoft.Maui.Controls.ScrollToRequestEventArgs e)
		{
			if (_listBox == null || VirtualView == null) return;

			var target = e.Mode == Microsoft.Maui.Controls.ScrollToMode.Position
				? GetPlatformItemAt(e.Index, e.GroupIndex)
				: GetPlatformItem(_listBox, e.Item);
			if (target == null) return;

			_listBox.ScrollIntoView(target);
			if (e.ScrollToPosition == Microsoft.Maui.Controls.ScrollToPosition.MakeVisible)
				return;

			_listBox.UpdateLayout();
			if (_listBox.ItemContainerGenerator.ContainerFromItem(target) is not FrameworkElement container ||
				FindScrollViewer(_listBox) is not WScrollViewer scrollViewer)
				return;

			var offset = container.TransformToAncestor(scrollViewer).Transform(new System.Windows.Point(0, 0));
			double Align(double position, double itemSize, double viewportSize) => e.ScrollToPosition switch
			{
				Microsoft.Maui.Controls.ScrollToPosition.Center => position - (viewportSize - itemSize) / 2,
				Microsoft.Maui.Controls.ScrollToPosition.End => position - (viewportSize - itemSize),
				_ => position,
			};

			if (scrollViewer.ScrollableHeight > 0)
				scrollViewer.ScrollToVerticalOffset(scrollViewer.VerticalOffset + Align(offset.Y, container.ActualHeight, scrollViewer.ViewportHeight));
			if (scrollViewer.ScrollableWidth > 0)
				scrollViewer.ScrollToHorizontalOffset(scrollViewer.HorizontalOffset + Align(offset.X, container.ActualWidth, scrollViewer.ViewportWidth));
		}

		object? GetPlatformItemAt(int index, int groupIndex)
		{
			if (_listBox == null || index < 0) return null;

			if (!_listBox.IsGrouped)
				return index < _listBox.Items.Count ? _listBox.Items[index] : null;

			var group = VirtualView.ItemsSource?.Cast<object>().ElementAtOrDefault(Math.Max(0, groupIndex));
			var item = (group as IEnumerable)?.Cast<object>().ElementAtOrDefault(index);
			return GetPlatformItem(_listBox, item);
		}

		static readonly DependencyProperty IsHorizontalGridProperty = DependencyProperty.RegisterAttached(
			"IsHorizontalGrid", typeof(bool), typeof(CollectionViewHandler), new PropertyMetadata(false));

		// As in WinUI, the mouse wheel scrolls a horizontal grid sideways; WPF's ScrollViewer
		// only maps the wheel to its vertical axis.
		static void OnHorizontalGridMouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
		{
			if (e.Handled || sender is not DependencyObject list || FindScrollViewer(list) is not WScrollViewer scroller
				|| scroller.ScrollableWidth <= 0)
				return;
			// A vertically scrollable control inside an item (ScrollView, Editor, nested list) or a
			// nested horizontal grid keeps the wheel; this handler sees the event first because it tunnels.
			for (var node = e.OriginalSource as DependencyObject; node != null && node != scroller; node = GetParent(node))
			{
				if (node is WScrollViewer { ScrollableHeight: > 0 })
					return;
				if (node != list && (bool)node.GetValue(IsHorizontalGridProperty)
					&& FindScrollViewer(node) is { ScrollableWidth: > 0 })
					return;
			}
			scroller.ScrollToHorizontalOffset(scroller.HorizontalOffset - e.Delta);
			e.Handled = true;
		}

		static DependencyObject? GetParent(DependencyObject node) =>
			node is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node);

		static WScrollViewer? FindScrollViewer(DependencyObject root)
		{
			for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
			{
				var child = VisualTreeHelper.GetChild(root, i);
				if (child is WScrollViewer scrollViewer)
					return scrollViewer;
				if (FindScrollViewer(child) is { } nested)
					return nested;
			}
			return null;
		}

		protected override void DisconnectHandler(FrameworkElement platformView)
		{
			VirtualView.ScrollToRequested -= OnScrollToRequested;
			UnsubscribeCollections();
			if (_observedItemsLayout != null)
				_observedItemsLayout.PropertyChanged -= OnItemsLayoutPropertyChanged;
			_observedItemsLayout = null;
			if (_themeChangedHandler != null)
				ThemeManager.ThemeChanged -= _themeChangedHandler;
			if (_listBox != null)
			{
				_listBox.SelectionChanged -= OnSelectionChanged;
				_listBox.ItemsSource = null;
				_listBox.ClearMauiViews();
				_listBox.MauiCollectionView = null;
			}
			base.DisconnectHandler(platformView);
		}

		public sealed class MauiGridItemsPanel : Panel
		{
			public static readonly DependencyProperty SpanProperty = DependencyProperty.RegisterAttached(
				nameof(Span), typeof(int), typeof(MauiGridItemsPanel),
				new FrameworkPropertyMetadata(1, FrameworkPropertyMetadataOptions.AffectsMeasure),
				value => (int)value >= 1);
			public static readonly DependencyProperty HorizontalSpacingProperty = DependencyProperty.RegisterAttached(
				nameof(HorizontalSpacing), typeof(double), typeof(MauiGridItemsPanel),
				new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsMeasure),
				IsValidSpacing);
			public static readonly DependencyProperty VerticalSpacingProperty = DependencyProperty.RegisterAttached(
				nameof(VerticalSpacing), typeof(double), typeof(MauiGridItemsPanel),
				new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsMeasure),
				IsValidSpacing);

			static bool IsValidSpacing(object value) => value is double spacing && double.IsFinite(spacing) && spacing >= 0;

			public int Span { get => (int)GetValue(SpanProperty); set => SetValue(SpanProperty, value); }
			public double HorizontalSpacing { get => (double)GetValue(HorizontalSpacingProperty); set => SetValue(HorizontalSpacingProperty, value); }
			public double VerticalSpacing { get => (double)GetValue(VerticalSpacingProperty); set => SetValue(VerticalSpacingProperty, value); }

			public static readonly DependencyProperty OrientationProperty = DependencyProperty.RegisterAttached(
				nameof(Orientation), typeof(System.Windows.Controls.Orientation), typeof(MauiGridItemsPanel),
				new FrameworkPropertyMetadata(System.Windows.Controls.Orientation.Vertical, FrameworkPropertyMetadataOptions.AffectsMeasure));

			// Vertical: Span columns, rows flow down. Horizontal: Span rows, columns flow right.
			public System.Windows.Controls.Orientation Orientation
			{
				get => (System.Windows.Controls.Orientation)GetValue(OrientationProperty);
				set => SetValue(OrientationProperty, value);
			}

			bool IsHorizontal => Orientation == System.Windows.Controls.Orientation.Horizontal;

			// The layout is written along the "cross" axis (divided by Span) and the "flow"
			// axis (lines of Span items); these map them onto x/y for the orientation.
			double CrossSpacing => IsHorizontal ? VerticalSpacing : HorizontalSpacing;
			double FlowSpacing => IsHorizontal ? HorizontalSpacing : VerticalSpacing;
			double Cross(System.Windows.Size size) => IsHorizontal ? size.Height : size.Width;
			double Flow(System.Windows.Size size) => IsHorizontal ? size.Width : size.Height;
			System.Windows.Size ToSize(double cross, double flow) =>
				IsHorizontal ? new System.Windows.Size(flow, cross) : new System.Windows.Size(cross, flow);

			protected override System.Windows.Size MeasureOverride(System.Windows.Size availableSize)
			{
				var span = Math.Max(1, Span);
				var availableCross = Cross(availableSize);
				var itemCross = double.IsInfinity(availableCross)
					? double.PositiveInfinity
					: Math.Max(0, (availableCross - (span - 1) * CrossSpacing) / span);
				var flow = 0.0;
				var maxCross = 0.0;
				for (var start = 0; start < InternalChildren.Count; start += span)
				{
					var line = 0.0;
					for (var index = start; index < Math.Min(start + span, InternalChildren.Count); index++)
					{
						var child = InternalChildren[index];
						child.Measure(ToSize(itemCross, double.PositiveInfinity));
						line = Math.Max(line, Flow(child.DesiredSize));
						maxCross = Math.Max(maxCross, Cross(child.DesiredSize));
					}
					flow += line + (start == 0 ? 0 : FlowSpacing);
				}
				return ToSize(
					double.IsInfinity(availableCross) ? maxCross * span + (span - 1) * CrossSpacing : availableCross,
					flow);
			}

			protected override System.Windows.Size ArrangeOverride(System.Windows.Size finalSize)
			{
				var span = Math.Max(1, Span);
				var itemCross = Math.Max(0, (Cross(finalSize) - (span - 1) * CrossSpacing) / span);
				var position = 0.0;
				for (var start = 0; start < InternalChildren.Count; start += span)
				{
					var end = Math.Min(start + span, InternalChildren.Count);
					var line = 0.0;
					for (var index = start; index < end; index++)
						line = Math.Max(line, Flow(InternalChildren[index].DesiredSize));
					for (var index = start; index < end; index++)
					{
						var cross = (index - start) * (itemCross + CrossSpacing);
						InternalChildren[index].Arrange(IsHorizontal
							? new System.Windows.Rect(position, cross, line, itemCross)
							: new System.Windows.Rect(cross, position, itemCross, line));
					}
					position += line + FlowSpacing;
				}
				return finalSize;
			}
		}

		/// <summary>
		/// Force re-materialization of all items by resetting ItemsSource.
		/// This causes PrepareContainerForItemOverride to run again with fresh MAUI views
		/// that pick up the new AppThemeBinding values.
		/// </summary>
		void RefreshItems()
		{
			if (_listBox == null || VirtualView == null) return;
			var source = _listBox.ItemsSource;
			if (source == null) return;
			_listBox.ItemsSource = null;
			_listBox.ItemsSource = source;
		}
	}

	enum GroupedItemKind { Header, Item, Footer }

	class GroupedItem
	{
		public object Data { get; set; }
		public GroupedItemKind Kind { get; }
		public GroupedItem(object data, GroupedItemKind kind) { Data = data; Kind = kind; }
	}

	/// <summary>
	/// Custom ListBox that creates MAUI-templated items via PrepareContainerForItemOverride.
	/// </summary>
	public class MauiCollectionListBox : WListBox
	{
		internal Microsoft.Maui.Controls.DataTemplate? MauiTemplate { get; set; }
		internal Microsoft.Maui.Controls.DataTemplate? MauiGroupHeaderTemplate { get; set; }
		internal Microsoft.Maui.Controls.DataTemplate? MauiGroupFooterTemplate { get; set; }
		internal bool IsGrouped { get; set; }
		internal Microsoft.Maui.Controls.CollectionView? MauiCollectionView { get; set; }
		readonly Dictionary<ListBoxItem, (Microsoft.Maui.Controls.CollectionView Owner, View View)> _itemMauiViews = new();
		readonly HashSet<ListBoxItem> _selectedContainers = new();

		protected override DependencyObject GetContainerForItemOverride() => new MauiCollectionListBoxItem();

		protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer()
			=> new MauiCollectionListBoxAutomationPeer(this);

		internal View[] GetNewlySelectedMauiViews()
		{
			var selected = _itemMauiViews.Keys.Where(container => container.IsSelected).ToArray();
			var views = selected.Where(container => !_selectedContainers.Contains(container))
				.Select(container => _itemMauiViews[container].View).ToArray();
			_selectedContainers.Clear();
			_selectedContainers.UnionWith(selected);
			return views;
		}

		void RemoveMauiView(ListBoxItem container)
		{
			if (container is MauiCollectionListBoxItem mauiContainer)
				mauiContainer.ClearAccessibility();
			if (!_itemMauiViews.Remove(container, out var entry))
				return;

			_selectedContainers.Remove(container);
			entry.Owner.RemoveLogicalChild(entry.View);
			container.Content = null;
			entry.View.DisconnectHandlers();
		}

		internal void ClearMauiViews()
		{
			foreach (var container in _itemMauiViews.Keys.ToArray())
				RemoveMauiView(container);
		}

		internal void RefreshMauiViews()
		{
			for (var index = 0; index < Items.Count; index++)
				if (ItemContainerGenerator.ContainerFromIndex(index) is ListBoxItem container)
					PrepareContainerForItemOverride(container, Items[index]);
		}

		protected override void ClearContainerForItemOverride(DependencyObject element, object item)
		{
			if (element is ListBoxItem container)
				RemoveMauiView(container);
			base.ClearContainerForItemOverride(element, item);
		}

		protected override void PrepareContainerForItemOverride(DependencyObject element, object item)
		{
			if (element is ListBoxItem previousContainer)
				RemoveMauiView(previousContainer);
			if (element is MauiCollectionListBoxItem container)
				container.PrepareAccessibility();
			base.PrepareContainerForItemOverride(element, item);

			if (element is not ListBoxItem lbi || MauiCollectionView == null) return;

			lbi.HorizontalContentAlignment = System.Windows.HorizontalAlignment.Stretch;
			lbi.Padding = new System.Windows.Thickness(0);

			try
			{
				object dataItem;
				Microsoft.Maui.Controls.DataTemplate? template;

				if (item is GroupedItem gi)
				{
					dataItem = gi.Data;
					template = gi.Kind == GroupedItemKind.Header ? MauiGroupHeaderTemplate
						: gi.Kind == GroupedItemKind.Footer ? MauiGroupFooterTemplate
						: MauiTemplate;

					if (gi.Kind != GroupedItemKind.Item)
					{
						lbi.IsHitTestVisible = true;
						lbi.Focusable = false;
					}
				}
				else
				{
					dataItem = item;
					template = MauiTemplate;
				}

				if (template == null)
				{
					lbi.Content = new TextBlock
					{
						Text = dataItem?.ToString() ?? "",
						Padding = new System.Windows.Thickness(8, 4, 8, 4),
					};
					return;
				}

				// Resolve DataTemplateSelector
				var resolvedTemplate = template;
				if (template is Microsoft.Maui.Controls.DataTemplateSelector selector)
					resolvedTemplate = selector.SelectTemplate(dataItem, MauiCollectionView);

				if (resolvedTemplate == null) return;

				var content = resolvedTemplate.CreateContent() as View;
				var mauiContext = MauiCollectionView.Handler?.MauiContext;
				if (content == null) return;

				content.BindingContext = dataItem;

				if (mauiContext == null) return;

				_itemMauiViews[lbi] = (MauiCollectionView, content);
				if (lbi.IsSelected)
					_selectedContainers.Add(lbi);
				MauiCollectionView.AddLogicalChild(content);
				var platformView = Microsoft.Maui.Platform.ElementExtensions.ToPlatform((IElement)content, mauiContext);
				lbi.Content = platformView;
				if (lbi is MauiCollectionListBoxItem mauiContainer)
					mauiContainer.MauiItemView = content;
			}
			catch (Exception ex)
			{
				RemoveMauiView(lbi);
				var dataText = (item is GroupedItem g ? g.Data : item)?.ToString() ?? "";
				lbi.Content = new TextBlock
				{
					Text = dataText,
					TextWrapping = TextWrapping.Wrap,
					Padding = new System.Windows.Thickness(8, 4, 8, 4),
				};
				System.Diagnostics.Debug.WriteLine($"[CollectionView] Template error for {dataText}: {ex.Message}");
			}
		}
	}
}
