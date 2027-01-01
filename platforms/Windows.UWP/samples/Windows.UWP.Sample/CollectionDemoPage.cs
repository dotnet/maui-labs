using System.Collections.ObjectModel;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using NativeListView = global::Windows.UI.Xaml.Controls.ListView;

namespace UwpSample;

public sealed class CollectionDemoPage : ContentPage
{
    readonly ObservableCollection<string> _items = new(Enumerable.Range(1, 1000).Select(i => $"Item {i}"));
    readonly CollectionView _collection;
    readonly Label _status = new() { Text = "Choose a selection mode, scroll or change the list." };
    int _next = 1001;

    public CollectionDemoPage()
    {
        Title = "CollectionView";
        _collection = new CollectionView
        {
            AutomationId = "CollectionDemo",
            ItemsSource = _items,
            SelectionMode = SelectionMode.Single,
            ItemTemplate = new DataTemplate(() =>
            {
                var label = new Label { Padding = new Thickness(12), FontSize = 20 };
#pragma warning disable IL2026 // The self binding has no reflected property path.
                label.SetBinding(Label.TextProperty, new Binding("."));
#pragma warning restore IL2026
                return label;
            }),
        };
        _collection.SelectionChanged += (_, e) =>
            _status.Text = $"Selected: {string.Join(", ", e.CurrentSelection)}";

        var modes = new Picker { Title = "Selection mode", WidthRequest = 170 };
        modes.Items.Add("None");
        modes.Items.Add("Single");
        modes.Items.Add("Multiple");
        modes.SelectedIndex = 1;
        modes.SelectedIndexChanged += (_, _) => _collection.SelectionMode = modes.SelectedIndex switch
        {
            0 => SelectionMode.None,
            1 => SelectionMode.Single,
            _ => SelectionMode.Multiple,
        };

        Button Action(string text, Action action)
        {
            var button = new Button { Text = text };
            button.Clicked += (_, _) => action();
            return button;
        }

        var controls = new VerticalStackLayout
        {
            Spacing = 4,
            Children =
            {
                new HorizontalStackLayout
                {
                    Spacing = 4,
                    Children =
                    {
                        modes,
                        Action("Add", () => _items.Insert(0, $"Added {_next++}")),
                        Action("Remove", () => { if (_items.Count > 0) _items.RemoveAt(0); }),
                        Action("Replace", () => { if (_items.Count > 0) _items[0] = $"Replaced {_next++}"; }),
                        Action("Move", () => { if (_items.Count > 1) _items.Move(0, 1); }),
                    },
                },
                new HorizontalStackLayout
                {
                    Spacing = 4,
                    Children =
                    {
                        Action("Scroll to 750", () =>
                        {
                            if (_items.Count > 750)
                                _collection.ScrollTo(750, position: ScrollToPosition.Center);
                            else
                                _status.Text = "There are fewer than 751 items.";
                        }),
                        Action("Scroll to last", () =>
                        {
                            if (_items.Count > 0) _collection.ScrollTo(_items[^1]);
                        }),
                        Action("Clear", () => _items.Clear()),
                        Action("Select first", () =>
                        {
                            if (_items.Count == 0) return;
                            if (_collection.SelectionMode == SelectionMode.Single)
                                _collection.SelectedItem = _items[0];
                            else if (_collection.SelectionMode == SelectionMode.Multiple)
                                _collection.UpdateSelectedItems([_items[0]]);
                        }),
                        Action("Count realized", () =>
                        {
                            if (_collection.Handler?.PlatformView is not NativeListView list)
                                throw new InvalidOperationException("The UWP CollectionView handler is unavailable.");
                            var count = 0;
                            for (var i = 0; i < list.Items.Count; i++)
                                if (list.ContainerFromIndex(i) is not null) count++;
                            _status.Text = $"Realized containers: {count} / {list.Items.Count}";
                        }),
                    },
                },
            },
        };
        var grid = new Grid
        {
            Padding = new Thickness(48, 12),
            RowDefinitions =
            {
                new RowDefinition { Height = GridLength.Auto },
                new RowDefinition { Height = GridLength.Star },
                new RowDefinition { Height = GridLength.Auto },
            },
        };
        grid.Add(controls, 0, 0);
        grid.Add(_collection, 0, 1);
        grid.Add(_status, 0, 2);
        Content = grid;
    }

    internal CollectionView Collection => _collection;
    internal ObservableCollection<string> Items => _items;
}
