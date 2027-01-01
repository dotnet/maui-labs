using System.Collections.ObjectModel;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using NativeListView = global::Windows.UI.Xaml.Controls.ListView;

namespace UwpSample.Pages;

public sealed class CollectionDemoPage : ContentPage
{
    readonly ObservableCollection<string> _items = new(Enumerable.Range(1, 1000).Select(i => $"Item {i}"));
    readonly CollectionView _collection;
    readonly Label _status = new() { Text = "Choose a selection mode, scroll or change the list." };
    readonly Button _remove;
    readonly Button _replace;
    readonly Button _move;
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

        _remove = Action("Remove", () => ChangeSelectedItems(replace: false));
        _replace = Action("Replace", () => ChangeSelectedItems(replace: true));
        _move = Action("Move", MoveSelectedItems);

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
                        _remove,
                        _replace,
                        _move,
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

    void ChangeSelectedItems(bool replace)
    {
        var indices = SelectedIndices();
        if (replace)
        {
            foreach (var index in indices)
                _items[index] = $"Replaced {_next++}";
        }
        else
        {
            foreach (var index in indices.Reverse())
                _items.RemoveAt(index);
        }
    }

    void MoveSelectedItems()
    {
        var blockedIndex = _items.Count;
        foreach (var index in SelectedIndices().Reverse())
        {
            if (index + 1 == blockedIndex)
                blockedIndex = index;
            else
                _items.Move(index, index + 1);
        }
    }

    int[] SelectedIndices()
    {
        IEnumerable<object> selected = _collection.SelectionMode switch
        {
            SelectionMode.Single when _collection.SelectedItem is { } item => [item],
            SelectionMode.Multiple => _collection.SelectedItems.ToArray(),
            _ => [],
        };
        var indices = selected.OfType<string>().Select(_items.IndexOf)
            .Where(index => index >= 0).Distinct().OrderBy(index => index).ToArray();
        if (indices.Length == 0)
            _status.Text = "Select at least one item.";
        return indices;
    }

    internal CollectionView Collection => _collection;
    internal ObservableCollection<string> Items => _items;
    internal Button RemoveButton => _remove;
    internal Button ReplaceButton => _replace;
    internal Button MoveButton => _move;
    internal string? Status => _status.Text;
}
