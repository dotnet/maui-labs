#if DEBUG
using System.Collections.ObjectModel;
using System.Text;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Platforms.Windows.UWP;
using Microsoft.Maui.Platforms.Windows.UWP.Handlers;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation.Peers;
using Windows.UI.Xaml.Controls;
using Maui = Microsoft.Maui.Controls;
using NativeListView = global::Windows.UI.Xaml.Controls.ListView;

using UwpSample.Pages;

namespace UwpSample.TestScenarios;

static class CollectionChecks
{
    public static void RunWhenLoaded()
    {
        var root = (FrameworkElement)global::Windows.UI.Xaml.Window.Current.Content;
        if (root.IsLoaded)
            Start();
        else
            root.Loaded += OnLoaded;

        void OnLoaded(object sender, RoutedEventArgs args)
        {
            root.Loaded -= OnLoaded;
            Start();
        }
    }

    static void Start()
    {
        var dispatcher = global::Windows.System.DispatcherQueue.GetForCurrentThread()
            ?? throw new InvalidOperationException("The UI dispatcher is unavailable.");
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new UiContext(dispatcher));
        try { Run(); }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
    }

    sealed class UiContext(global::Windows.System.DispatcherQueue dispatcher) : SynchronizationContext
    {
        public override void Post(SendOrPostCallback callback, object? state)
        {
            if (!dispatcher.TryEnqueue(() =>
            {
                var previous = Current;
                SetSynchronizationContext(this);
                try { callback(state); }
                finally { SetSynchronizationContext(previous); }
            }))
                throw new InvalidOperationException("The UI dispatcher rejected a collection check.");
        }
    }

    static async void Run()
    {
        var report = new StringBuilder();
        var app = (Maui.Application)((MauiUWPApplication)global::Windows.UI.Xaml.Application.Current).Application;
        var window = app.Windows[0];
        var previousPage = window.Page;
        try
        {
            var demo = new CollectionDemoPage();
            window.Page = new Maui.NavigationPage(demo);
            await Until(() => demo.Collection.Handler?.PlatformView is NativeListView { Items.Count: 1000 },
                "Native list receives 1,000 items");
            var native = (NativeListView)demo.Collection.Handler!.PlatformView!;
            CheckAttachment(demo.Collection.Handler.MauiContext!, Check);
            await Until(() => ItemText(native, 0) == demo.Items[0], "First template binds its item");
            var count = Enumerable.Range(0, native.Items.Count).Count(i => native.ContainerFromIndex(i) is not null);
            Check(count > 0 && count < 500, $"List virtualizes containers ({count}/1000)");

            var originalTemplate = demo.Collection.ItemTemplate;
            demo.Collection.ItemTemplate = new TestTemplateSelector();
            await Until(() => ItemText(native, 0) == "Selected template", "DataTemplateSelector realizes its template");
            demo.Collection.ItemTemplate = originalTemplate;
            await Until(() => ItemText(native, 0) == demo.Items[0], "Replacing template restores item binding");

            var changes = 0;
            demo.Collection.SelectionChanged += (_, _) => changes++;
            native.SelectedIndex = 1;
            await Until(() => Equals(demo.Collection.SelectedItem, demo.Items[1]), "Native single selection updates MAUI");
            Check(changes == 1, "Single selection sends one notification");
            demo.Collection.SelectedItem = demo.Items[2];
            await Until(() => native.SelectedIndex == 2, "MAUI single selection updates native selection");
            demo.Collection.SelectionMode = Maui.SelectionMode.Multiple;
            demo.Collection.UpdateSelectedItems([demo.Items[1], demo.Items[3]]);
            await Until(() => native.SelectedItems.Count == 2, "MAUI multiple selection reaches native list");
            native.SelectedItems.Clear();
            native.SelectedItems.Add(native.Items[4]);
            await Until(() => demo.Collection.SelectedItems.Count == 1 &&
                Equals(demo.Collection.SelectedItems[0], demo.Items[4]), "Native multiple selection updates MAUI");
            demo.Collection.SelectionMode = Maui.SelectionMode.None;
            Check(native.SelectionMode == global::Windows.UI.Xaml.Controls.ListViewSelectionMode.None, "None disables native selection");
            demo.Collection.SelectionMode = Maui.SelectionMode.Single;

            demo.Items.Insert(0, "Inserted");
            await Until(() => native.Items.Count == 1001 && ItemText(native, 0) == "Inserted", "Insertion updates binding");
            demo.Items[0] = "Replaced";
            await Until(() => ItemText(native, 0) == "Replaced", "Replacement updates binding");
            demo.Items.Move(0, 1);
            await Until(() => ItemText(native, 1) == "Replaced", "Move updates binding");
            demo.Items.RemoveAt(1);
            await Until(() => native.Items.Count == 1000 && ItemText(native, 0) == demo.Items[0], "Removal updates binding");

            var scrollEvents = 0;
            demo.Collection.Scrolled += (_, _) => scrollEvents++;
            demo.Collection.ScrollTo(750, position: ScrollToPosition.Center);
            await Until(() => ItemText(native, 750) == demo.Items[750], "Scrolling realizes and binds item 750");
            await Until(() => scrollEvents > 0, "Scrolling reports MAUI scroll events");
            count = Enumerable.Range(0, native.Items.Count).Count(i => native.ContainerFromIndex(i) is not null);
            Check(count > 0 && count < 500, $"Scrolling keeps containers virtualized ({count}/1000)");

            var oldItems = demo.Items;
            var replacement = new ObservableCollection<string>(Enumerable.Range(1, 50).Select(i => $"New {i}"));
            Task.Run(() => oldItems.Add("Queued stale update")).GetAwaiter().GetResult();
            demo.Collection.ItemsSource = replacement;
            await Until(() => native.Items.Count == 50, "Replacing source updates list");
            await Task.Delay(100);
            Check(native.Items.Count == 50, "Queued old-source update is ignored");
            oldItems.Add("Stale");
            Check(native.Items.Count == 50, "Old source is detached");
            await Task.Run(() => replacement.Add("Background update"));
            await Until(() => native.Items.Count == 51, "Background source update reaches the UI thread");
            replacement.Clear();
            await Until(() => native.Items.Count == 0, "Reset clears list");
            var rejectedGrouping = false;
            try { demo.Collection.IsGrouped = true; }
            catch (NotSupportedException) { rejectedGrouping = true; }
            finally { demo.Collection.IsGrouped = false; }
            Check(rejectedGrouping, "Grouping is explicitly rejected");
            demo.Collection.Handler!.DisconnectHandler();
            replacement.Add("After disconnect");
            await Task.Delay(100);
            Check(native.Items.Count == 0, "Disconnect clears native items and detaches the source");

            var actionsDemo = new CollectionDemoPage();
            window.Page = new Maui.NavigationPage(actionsDemo);
            await Until(() => actionsDemo.Collection.Handler?.PlatformView is NativeListView { Items.Count: 1000 } &&
                actionsDemo.RemoveButton.Handler?.PlatformView is global::Windows.UI.Xaml.Controls.Button &&
                actionsDemo.ReplaceButton.Handler?.PlatformView is global::Windows.UI.Xaml.Controls.Button &&
                actionsDemo.MoveButton.Handler?.PlatformView is global::Windows.UI.Xaml.Controls.Button,
                "Collection action buttons are attached");
            var actionsNative = (NativeListView)actionsDemo.Collection.Handler!.PlatformView!;

            async Task ResetActions(Maui.SelectionMode mode)
            {
                actionsDemo.Collection.SelectionMode = Maui.SelectionMode.None;
                actionsDemo.Collection.SelectedItem = null;
                actionsDemo.Collection.UpdateSelectedItems([]);
                actionsDemo.Items.Clear();
                foreach (var item in new[] { "A", "B", "C", "D", "E" })
                    actionsDemo.Items.Add(item);
                actionsDemo.Collection.SelectionMode = mode;
                await Until(() => actionsNative.Items.Count == 5 && ItemText(actionsNative, 0) == "A",
                    $"Action list reset in {mode} mode");
            }

            static void Click(Maui.Button button) =>
                new ButtonAutomationPeer((global::Windows.UI.Xaml.Controls.Button)button.Handler!.PlatformView!).Invoke();

            await ResetActions(Maui.SelectionMode.Single);
            actionsDemo.Collection.SelectedItem = "C";
            await Until(() => actionsNative.SelectedIndex == 2, "Single remove selection reaches native list");
            Click(actionsDemo.RemoveButton);
            await Until(() => actionsNative.Items.Count == 4, "Single remove reaches native list");
            Check(actionsDemo.Items.SequenceEqual(new[] { "A", "B", "D", "E" }) &&
                actionsDemo.Collection.SelectedItem is null, "Remove targets selected non-first item");

            await ResetActions(Maui.SelectionMode.Multiple);
            actionsDemo.Collection.UpdateSelectedItems(["B", "D"]);
            await Until(() => actionsNative.SelectedItems.Count == 2, "Multiple remove selection reaches native list");
            Click(actionsDemo.RemoveButton);
            await Until(() => actionsNative.Items.Count == 3, "Multiple remove reaches native list");
            Check(actionsDemo.Items.SequenceEqual(new[] { "A", "C", "E" }) &&
                actionsDemo.Collection.SelectedItems.Count == 0, "Remove targets all selected items");

            await ResetActions(Maui.SelectionMode.Single);
            actionsDemo.Collection.SelectedItem = "C";
            await Until(() => actionsNative.SelectedIndex == 2, "Single replace selection reaches native list");
            Click(actionsDemo.ReplaceButton);
            await Until(() => ItemText(actionsNative, 2) == "Replaced 1001", "Single replace reaches native list");
            Check(actionsDemo.Items.SequenceEqual(new[] { "A", "B", "Replaced 1001", "D", "E" }) &&
                actionsDemo.Collection.SelectedItem is null && actionsNative.SelectedIndex == -1,
                "Replace targets selected non-first item and clears selection");

            await ResetActions(Maui.SelectionMode.Multiple);
            actionsDemo.Collection.UpdateSelectedItems(["B", "D"]);
            await Until(() => actionsNative.SelectedItems.Count == 2, "Multiple replace selection reaches native list");
            Click(actionsDemo.ReplaceButton);
            await Until(() => ItemText(actionsNative, 1) == "Replaced 1002" &&
                ItemText(actionsNative, 3) == "Replaced 1003", "Multiple replace reaches native list");
            Check(actionsDemo.Items.SequenceEqual(new[] { "A", "Replaced 1002", "C", "Replaced 1003", "E" }) &&
                actionsDemo.Collection.SelectedItems.Count == 0 && actionsNative.SelectedItems.Count == 0,
                "Replace targets all selected items and clears selection");

            await ResetActions(Maui.SelectionMode.Single);
            actionsDemo.Collection.SelectedItem = "C";
            await Until(() => actionsNative.SelectedIndex == 2, "Single move selection reaches native list");
            Click(actionsDemo.MoveButton);
            await Until(() => ItemText(actionsNative, 3) == "C", "Single move reaches native list");
            Check(actionsDemo.Items.SequenceEqual(new[] { "A", "B", "D", "C", "E" }) &&
                Equals(actionsDemo.Collection.SelectedItem, "C") && actionsNative.SelectedIndex == 3,
                "Move shifts selected non-first item and keeps it selected");

            await ResetActions(Maui.SelectionMode.Multiple);
            actionsDemo.Collection.UpdateSelectedItems(["B", "D"]);
            await Until(() => actionsNative.SelectedItems.Count == 2, "Multiple move selection reaches native list");
            Click(actionsDemo.MoveButton);
            await Until(() => ItemText(actionsNative, 2) == "B" && ItemText(actionsNative, 4) == "D",
                "Multiple move reaches native list");
            Check(actionsDemo.Items.SequenceEqual(new[] { "A", "C", "B", "E", "D" }) &&
                actionsDemo.Collection.SelectedItems.Count == 2 &&
                actionsDemo.Collection.SelectedItems.Contains("B") && actionsDemo.Collection.SelectedItems.Contains("D") &&
                actionsNative.SelectedItems.Count == 2, "Move shifts all selected items and keeps them selected");

            await ResetActions(Maui.SelectionMode.Multiple);
            actionsDemo.Collection.UpdateSelectedItems(["B", "C"]);
            await Until(() => actionsNative.SelectedItems.Count == 2, "Adjacent move selection reaches native list");
            Click(actionsDemo.MoveButton);
            await Until(() => ItemText(actionsNative, 2) == "B" && ItemText(actionsNative, 3) == "C",
                "Adjacent move reaches native list");
            Check(actionsDemo.Items.SequenceEqual(new[] { "A", "D", "B", "C", "E" }) &&
                actionsDemo.Collection.SelectedItems.Count == 2 && actionsNative.SelectedItems.Count == 2,
                "Move preserves selected block order");

            await ResetActions(Maui.SelectionMode.Multiple);
            actionsDemo.Collection.UpdateSelectedItems(["A", "D", "E"]);
            await Until(() => actionsNative.SelectedItems.Count == 3, "Bottom block selection reaches native list");
            Click(actionsDemo.MoveButton);
            await Until(() => ItemText(actionsNative, 1) == "A", "Unblocked item moves above bottom block");
            Check(actionsDemo.Items.SequenceEqual(new[] { "B", "A", "C", "D", "E" }) &&
                actionsDemo.Collection.SelectedItems.Count == 3 && actionsNative.SelectedItems.Count == 3,
                "Move leaves bottom block in place without blocking other selections");

            foreach (var mode in new[] { Maui.SelectionMode.Single, Maui.SelectionMode.Multiple, Maui.SelectionMode.None })
            {
                await ResetActions(mode);
                foreach (var button in new[] { actionsDemo.RemoveButton, actionsDemo.ReplaceButton, actionsDemo.MoveButton })
                {
                    Click(button);
                    Check(actionsDemo.Items.SequenceEqual(new[] { "A", "B", "C", "D", "E" }) &&
                        actionsNative.Items.Count == 5 && actionsDemo.Status == "Select at least one item.",
                        $"{button.Text} without selection in {mode} mode leaves items unchanged");
                }
            }

            report.AppendLine("PASS");
        }
        catch (Exception exception)
        {
            report.AppendLine($"FAIL: {exception}");
        }
        finally
        {
            try { window.Page = previousPage; }
            catch (Exception exception) { report.AppendLine($"FAIL: restore page: {exception}"); }
            File.WriteAllText(Path.Combine(global::Windows.Storage.ApplicationData.Current.LocalFolder.Path,
                "collection-checks.log"), report.ToString());
        }

        void Check(bool condition, string name)
        {
            report.AppendLine($"{(condition ? "PASS" : "FAIL")}: {name}");
            if (!condition)
                throw new InvalidOperationException(name);
        }

        async Task Until(Func<bool> condition, string name)
        {
            for (var attempt = 0; attempt < 100; attempt++)
            {
                if (condition())
                {
                    Check(true, name);
                    return;
                }
                await Task.Delay(50);
            }
            Check(false, name);
        }
    }

    static string? ItemText(NativeListView list, int index) =>
        (list.ContainerFromIndex(index) as ListViewItem)?.ContentTemplateRoot is ContentControl host &&
        host.Content is TextBlock text ? text.Text : null;

    static void CheckAttachment(Microsoft.Maui.IMauiContext context, Action<bool, string> check)
    {
        var handler = new CollectionViewHandler();
        handler.SetMauiContext(context);
        try
        {
            var empty = new CollectionView();
            handler.SetVirtualView(empty);
            var platform = handler.PlatformView;
            check(platform.Items.Count == 0, "Empty CollectionView attaches for the first time");
            handler.SetVirtualView(empty);
            check(ReferenceEquals(platform, handler.PlatformView), "Same-view assignment retains native list");

            var oldSource = new ObservableCollection<string> { "Old item" };
            var populated = new CollectionView { ItemsSource = oldSource };
            handler.SetVirtualView(populated);
            check(platform.Items.Count == 1 && empty.Handler is null, "Rebinding attaches populated view");
            var source = new ObservableCollection<string> { "New item" };
            var replacement = new CollectionView { ItemsSource = source, SelectionMode = Maui.SelectionMode.Single };
            handler.SetVirtualView(replacement);
            oldSource.Add("Detached item");
            check(platform.Items.Count == 1 && populated.Handler is null, "Rebinding detaches the old source");
            var notifications = 0;
            replacement.SelectionChanged += (_, _) => notifications++;
            platform.SelectedIndex = 0;
            check(Equals(replacement.SelectedItem, source[0]) && notifications == 1,
                "Rebinding keeps one selection subscription");
            ((Microsoft.Maui.IElementHandler)handler).DisconnectHandler();
            check(replacement.Handler is null && platform.Items.Count == 0, "Disconnect clears attachment");
            handler.SetVirtualView(replacement);
            var reconnected = handler.PlatformView;
            source.Add("After reconnect");
            check(reconnected.Items.Count == 2, "Reconnect recreates native list and observes source once");
        }
        finally
        {
            ((Microsoft.Maui.IElementHandler)handler).DisconnectHandler();
        }
    }

    sealed class TestTemplateSelector : Maui.DataTemplateSelector
    {
        readonly Maui.DataTemplate _template = new(() => new Maui.Label { Text = "Selected template" });
        protected override Maui.DataTemplate OnSelectTemplate(object item, BindableObject container) => _template;
    }
}
#endif
