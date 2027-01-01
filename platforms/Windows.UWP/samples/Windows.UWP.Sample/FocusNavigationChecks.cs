#if DEBUG
using System.Text;
using Microsoft.Maui;
using Microsoft.Maui.Platforms.Windows.UWP;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using XControl = Windows.UI.Xaml.Controls.Control;

namespace UwpSample;

/// <summary>Opt-in checks against the deployed sample's real native focus tree.</summary>
static class FocusNavigationChecks
{
    public static void RunWhenLoaded()
    {
        // The checks target the Controls page without the sample's navigation bar.
        var app = (Microsoft.Maui.Controls.Application)((MauiUWPApplication)global::Windows.UI.Xaml.Application.Current).Application;
        app.Windows[0].Page = new ControlsPage();
        var root = (FrameworkElement)global::Windows.UI.Xaml.Window.Current.Content;
        if (root.IsLoaded)
            Run(root);
        else
            root.Loaded += OnLoaded;

        void OnLoaded(object sender, RoutedEventArgs args)
        {
            root.Loaded -= OnLoaded;
            Run(root);
        }
    }

    static async void Run(FrameworkElement root)
    {
        var report = new StringBuilder();
        try
        {
            await root.Dispatcher.RunAsync(global::Windows.UI.Core.CoreDispatcherPriority.Low, () => { });
            root.UpdateLayout();
            await NextFrame();
            await NextFrame();
            var controls = Descendants(root).OfType<XControl>().ToArray();
            var card = controls.Single(c => c.GetType().Name == "FocusProxy"
                && VisualTreeHelper.GetParent(c).GetType().Name == "BorderPanel");
            var button = controls.OfType<Button>().Single(b => Equals(b.Content, "Click me"));
            report.AppendLine($"Gamepads: {(global::Windows.Gaming.Input.Gamepad.Gamepads.Count)}");
            report.AppendLine($"Card: {card.ActualWidth}x{card.ActualHeight}, tab={card.IsTabStop}, "
                + $"hitTest={card.IsHitTestVisible}, enabled={card.IsEnabled}, visibility={card.Visibility}");
            Check(button.Focus(FocusState.Keyboard), "Button accepts focus");
            var options = new FindNextElementOptions { SearchRoot = root };
            var candidate = FocusManager.FindNextElement(FocusNavigationDirection.Up, options);
            report.AppendLine($"Up candidate: {candidate?.GetType().FullName ?? "none"}");
            Check(ReferenceEquals(candidate, card), "Up from Button selects card");
            Check(FocusManager.TryMoveFocus(FocusNavigationDirection.Up, options), "Up moves focus");
            Check(ReferenceEquals(FocusManager.GetFocusedElement(), card), "Card receives directional focus");
            Check(FocusManager.TryMoveFocus(FocusNavigationDirection.Down, options), "Down moves focus");
            Check(ReferenceEquals(FocusManager.GetFocusedElement(), button), "Down returns to Button");

            var app = (Microsoft.Maui.Controls.Application)((MauiUWPApplication)global::Windows.UI.Xaml.Application.Current).Application;
            var page = (ControlsPage)app.Windows[0].Page!;
            var layout = (Microsoft.Maui.Controls.VerticalStackLayout)((Microsoft.Maui.Controls.ScrollView)page.Content).Content;
            var border = layout.Children.OfType<Microsoft.Maui.Controls.Border>().Single();
            var taps = border.GestureRecognizers.ToArray();
            var host = (Panel)border.Handler!.PlatformView!;

            var scroll = (ScrollViewer)page.Content.Handler!.PlatformView!;
            scroll.ChangeView(null, 80, null, true);
            await Settle();
            CheckCandidate(card, "Card remains reachable after scrolling");
            scroll.ChangeView(null, 0, null, true);
            var width = root.Width;
            root.Width = root.ActualWidth - 100;
            await Settle();
            CheckCandidate(card, "Card remains reachable after resizing");
            Check(Math.Abs(card.ActualWidth - host.ActualWidth) < 1, "Proxy tracks resized card bounds");
            root.Width = width;
            await Settle();

            border.IsEnabled = false;
            await Settle();
            CheckSkipped("Disabled card is skipped");
            border.IsEnabled = true;
            border.IsVisible = false;
            await Settle();
            CheckSkipped("Collapsed card is skipped");
            border.IsVisible = true;
            border.GestureRecognizers.Clear();
            await Settle();
            CheckSkipped("Card without recognizers is skipped");
            foreach (var tap in taps)
                border.GestureRecognizers.Add(tap);
            await Settle();
            CheckCandidate(card, "Restored card is reachable");

            var content = border.Content;
            border.Content = new Microsoft.Maui.Controls.Label { Text = "Replacement content" };
            await Settle();
            Check(host.Children.OfType<XControl>().Count(IsProxy) == 1, "Content replacement keeps one proxy");
            CheckCandidate(card, "Card remains reachable after content replacement");

            var child = new Microsoft.Maui.Controls.Button { Text = "Nested button" };
            border.Content = child;
            await Settle();
            var nativeChild = (Button)child.Handler!.PlatformView!;
            var center = nativeChild.TransformToVisual(root).TransformPoint(new global::Windows.Foundation.Point(
                nativeChild.ActualWidth / 2, nativeChild.ActualHeight / 2));
            var hits = VisualTreeHelper.FindElementsInHostCoordinates(center, root).ToList();
            Check(hits.Contains(nativeChild) && (!hits.Contains(card) || hits.IndexOf(nativeChild) < hits.IndexOf(card)),
                "Proxy does not cover nested button pointer input");

            border.Content = content;
            await Settle();
            CheckCandidate(card, "Card remains reachable after restoring content");
            Check(card.Focus(FocusState.Keyboard), "Card accepts keyboard focus");
            var picture = layout.Children.OfType<Microsoft.Maui.Controls.Image>().Single();
            var imageProxy = ((Panel)picture.Handler!.PlatformView!).Children.OfType<XControl>().Single(IsProxy);
            Check(ReferenceEquals(FocusManager.FindNextElement(FocusNavigationDirection.Up, options), imageProxy),
                "Image host is reachable above card");
            var source = picture.Source;
            picture.Source = null;
            picture.Source = source;
            await Settle();
            Check(((Panel)picture.Handler.PlatformView!).Children.OfType<XControl>().Count(IsProxy) == 1,
                "Image source replacement keeps one proxy");
            Check(card.Focus(FocusState.Keyboard), "Card accepts keyboard focus");
            Check(ReferenceEquals(FocusManager.FindNextElement(FocusNavigationDirection.Up, options), imageProxy),
                "Image remains reachable after source replacement");

            var tappableLayout = new Microsoft.Maui.Controls.VerticalStackLayout
            {
                Children = { new Microsoft.Maui.Controls.Label { Text = "Tappable layout" } },
            };
            tappableLayout.GestureRecognizers.Add(new Microsoft.Maui.Controls.TapGestureRecognizer());
            layout.Children.Insert(layout.Children.IndexOf(border) + 1, tappableLayout);
            await Settle();
            var layoutProxy = ((Panel)tappableLayout.Handler!.PlatformView!).Children.OfType<XControl>().Single(IsProxy);
            CheckCandidate(layoutProxy, "Layout host is reachable above Button");
            layout.Children.Remove(tappableLayout);
            await Settle();
            CheckCandidate(card, "Card remains reachable after layout rebuild");

            border.Handler!.DisconnectHandler();
            Check(!card.IsTabStop && !host.Children.Contains(card), "Disconnect removes focus target");
            app.Windows[0].Page = new ControlsPage();
            var freshRoot = (FrameworkElement)global::Windows.UI.Xaml.Window.Current.Content;
            freshRoot.UpdateLayout();
            await NextFrame();
            await NextFrame();
            var freshButton = Descendants(freshRoot).OfType<Button>().Single(b => Equals(b.Content, "Click me"));
            Check(freshButton.Focus(FocusState.Keyboard), "Fresh sample starts input checks on Button");
            TraceInput(freshRoot);
            report.AppendLine("PASS");
        }
        catch (Exception exception)
        {
            report.AppendLine($"FAIL: {exception}");
        }

        File.WriteAllText(Path.Combine(global::Windows.Storage.ApplicationData.Current.LocalFolder.Path,
            "focus-navigation-checks.log"), report.ToString());

        void Check(bool condition, string name)
        {
            report.AppendLine($"{(condition ? "PASS" : "FAIL")}: {name}");
            if (!condition)
                throw new InvalidOperationException(name);
        }

        void CheckCandidate(XControl expected, string name)
        {
            var button = Descendants(root).OfType<Button>().Single(b => Equals(b.Content, "Click me"));
            Check(button.Focus(FocusState.Keyboard), "Button accepts focus");
            Check(ReferenceEquals(FocusManager.FindNextElement(FocusNavigationDirection.Up,
                new FindNextElementOptions { SearchRoot = root }), expected), name);
        }

        void CheckSkipped(string name)
        {
            var card = Descendants(root).OfType<XControl>().Single(c => IsProxy(c)
                && VisualTreeHelper.GetParent(c).GetType().Name == "BorderPanel");
            var button = Descendants(root).OfType<Button>().Single(b => Equals(b.Content, "Click me"));
            Check(button.Focus(FocusState.Keyboard), "Button accepts focus");
            Check(!ReferenceEquals(FocusManager.FindNextElement(FocusNavigationDirection.Up,
                new FindNextElementOptions { SearchRoot = root }), card), name);
        }

        async Task Settle()
        {
            root.UpdateLayout();
            await NextFrame();
            await NextFrame();
        }
    }

    static bool IsProxy(XControl control) => control.GetType().Name == "FocusProxy";

    static void TraceInput(FrameworkElement root)
    {
        root.AddHandler(UIElement.KeyUpEvent, new KeyEventHandler((_, args) => Write($"KeyUp {args.Key}")), true);
        root.AddHandler(UIElement.TappedEvent, new TappedEventHandler((_, _) => Write("Tapped")), true);

        void Write(string input)
        {
            var status = Descendants(root).OfType<TextBlock>().Single(t =>
                global::Windows.UI.Xaml.Automation.AutomationProperties.GetAutomationId(t) == "Status");
            File.AppendAllText(Path.Combine(global::Windows.Storage.ApplicationData.Current.LocalFolder.Path,
                "focus-navigation-checks.log"),
                $"INPUT: {input}, focus={FocusManager.GetFocusedElement()?.GetType().Name}, status={status.Text}{Environment.NewLine}");
        }
    }

    internal static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            yield return child;
            foreach (var descendant in Descendants(child))
                yield return descendant;
        }
    }

    static Task NextFrame()
    {
        var completion = new TaskCompletionSource();
        CompositionTarget.Rendering += OnRendering;
        return completion.Task;

        void OnRendering(object? sender, object args)
        {
            CompositionTarget.Rendering -= OnRendering;
            completion.SetResult();
        }
    }
}
#endif
