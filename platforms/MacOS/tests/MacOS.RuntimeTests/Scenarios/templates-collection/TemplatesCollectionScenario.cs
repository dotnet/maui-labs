using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using AppKit;
using CoreGraphics;
using Foundation;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace MacOS.RuntimeTests.Scenarios.TemplatesCollection;

static class Registration
{
    [ModuleInitializer]
    public static void Register() =>
        ScenarioRegistry.Register(new("templates-collection", 5,
            context => new TemplatesCollectionScenario().CreateDelegate(context),
            ExpectedAssertions: 37));
}

sealed class TemplatesCollectionScenario : MauiRuntimeScenario
{
    sealed class EqualByKey(int id, string key)
    {
        public int Id { get; } = id;
        public string Key { get; } = key;
        public override bool Equals(object? obj) => obj is EqualByKey other && Key == other.Key;
        public override int GetHashCode() => Key.GetHashCode(StringComparison.Ordinal);
        public override string ToString() => $"{Key}-{Id}";
    }

    sealed class HeaderFooterVm(string headerText, string footerText) : INotifyPropertyChanged
    {
        public string HeaderText { get; } = headerText;
        public string FooterText { get; } = footerText;
#pragma warning disable CS0067
        public event PropertyChangedEventHandler? PropertyChanged;
#pragma warning restore CS0067
    }

    sealed class EmptyViewSelector : DataTemplateSelector
    {
        readonly DataTemplate _template = new(() =>
        {
            var label = new Label();
            label.SetBinding(Label.TextProperty, ".");
            return label;
        });

        public int Calls { get; private set; }

        protected override DataTemplate OnSelectTemplate(object item, BindableObject container)
        {
            Calls++;
            return _template;
        }
    }

    static readonly System.Reflection.PropertyInfo? s_isItemSelectedProperty = typeof(VisualElement).GetProperty(
        "IsItemSelected", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);

    // Null on MAUI releases without VisualElement.IsItemSelected.
    static bool? ReadIsItemSelected(VisualElement element) => (bool?)s_isItemSelectedProperty?.GetValue(element);

    static async Task ScrollToEdgeAsync(CollectionView collectionView, bool bottom)
    {
        // Rows are re-measured as they realize, so repeat until the document height settles.
        for (var attempt = 0; attempt < 4; attempt++)
        {
            var scrollView = (NSScrollView)collectionView.Handler!.PlatformView!;
            var documentHeight = scrollView.DocumentView!.Frame.Height;
            var viewportHeight = scrollView.ContentView.Bounds.Height;
            var y = bottom ? Math.Max(0, documentHeight - viewportHeight) : 0;
            scrollView.ContentView.ScrollToPoint(new CGPoint(0, y));
            scrollView.ReflectScrolledClipView(scrollView.ContentView);
            await SettleAsync();
        }
    }

    static readonly Color TemplateCheckedColor = Colors.DodgerBlue;
    static readonly Color TemplateUncheckedColor = Colors.Transparent;
    static readonly Color VsmSelectedColor = Colors.Purple;
    static readonly Color VsmNormalColor = Colors.Transparent;

    RadioButton _nativeRb1 = null!;
    RadioButton _nativeRb2 = null!;
    RadioButton _nativeOtherGroupRb = null!;
    RadioButton _templatedRb1 = null!;
    RadioButton _templatedRb2 = null!;
    RadioButton _templatedOtherGroupRb = null!;
    RadioButton _implicitStyledRb = null!;
    RadioButton _viewContentRb = null!;
    ControlTemplate _cardTemplate = null!;

    IndicatorView _indicatorView = null!;
    ObservableCollection<string> _indicatorItems = null!;
    DataTemplate _indicatorTemplateB = null!;

    CollectionView _headerFooterCv = null!;
    Label _headerViewLabel = null!;
    Label? _footerTemplateLabel;
    Border? _hfRowRoot;

    CollectionView _vsmSingleCv = null!;
    CollectionView _vsmMultipleCv = null!;
    CollectionView _plainCv = null!;
    CollectionView _equalItemsCv = null!;
    readonly Dictionary<string, Border> _vsmSingleRoots = new();
    readonly Dictionary<string, Border> _vsmMultipleRoots = new();
    readonly Dictionary<string, Border> _plainRoots = new();
    readonly List<Border> _equalItemRoots = new();

    static ControlTemplate CreateCardRadioTemplate() => new(() =>
    {
        var border = new Border
        {
            WidthRequest = 90,
            HeightRequest = 36,
            StrokeThickness = 2,
            Stroke = Colors.Gray,
            BackgroundColor = TemplateUncheckedColor,
            Content = new ContentPresenter
            {
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center,
            }
        };

        var group = new VisualStateGroup { Name = "CheckedStates" };
        var checkedState = new VisualState { Name = "Checked" };
        checkedState.Setters.Add(new Setter { Property = VisualElement.BackgroundColorProperty, Value = TemplateCheckedColor });
        checkedState.Setters.Add(new Setter { Property = Border.StrokeProperty, Value = Colors.White });
        var uncheckedState = new VisualState { Name = "Unchecked" };
        uncheckedState.Setters.Add(new Setter { Property = VisualElement.BackgroundColorProperty, Value = TemplateUncheckedColor });
        uncheckedState.Setters.Add(new Setter { Property = Border.StrokeProperty, Value = Colors.Gray });
        group.States.Add(checkedState);
        group.States.Add(uncheckedState);
        VisualStateManager.SetVisualStateGroups(border, new VisualStateGroupList { group });

        return border;
    });

    static DataTemplate CreateVsmItemTemplate(Dictionary<string, Border>? roots, List<Border>? orderedRoots = null) => new(() =>
    {
        var label = new Label { VerticalOptions = LayoutOptions.Center, Margin = new Thickness(8, 0) };
        label.SetBinding(Label.TextProperty, ".");

        var border = new Border
        {
            HeightRequest = 30,
            StrokeThickness = 0,
            BackgroundColor = VsmNormalColor,
            Content = label,
        };

        var group = new VisualStateGroup { Name = "CommonStates" };
        var normalState = new VisualState { Name = VisualStateManager.CommonStates.Normal };
        normalState.Setters.Add(new Setter { Property = VisualElement.BackgroundColorProperty, Value = VsmNormalColor });
        var selectedState = new VisualState { Name = VisualStateManager.CommonStates.Selected };
        selectedState.Setters.Add(new Setter { Property = VisualElement.BackgroundColorProperty, Value = VsmSelectedColor });
        var disabledState = new VisualState { Name = VisualStateManager.CommonStates.Disabled };
        disabledState.Setters.Add(new Setter { Property = VisualElement.BackgroundColorProperty, Value = Colors.DarkGray });
        group.States.Add(normalState);
        group.States.Add(selectedState);
        group.States.Add(disabledState);
        VisualStateManager.SetVisualStateGroups(border, new VisualStateGroupList { group });

        if (roots != null)
        {
            border.BindingContextChanged += (_, _) =>
            {
                if (border.BindingContext is string key)
                    roots[key] = border;
            };
        }

        if (orderedRoots != null && !orderedRoots.Contains(border))
            orderedRoots.Add(border);

        return border;
    });

    static DataTemplate CreatePlainItemTemplate(Dictionary<string, Border> roots) => new(() =>
    {
        var label = new Label { VerticalOptions = LayoutOptions.Center, Margin = new Thickness(8, 0) };
        label.SetBinding(Label.TextProperty, ".");

        var border = new Border
        {
            HeightRequest = 30,
            StrokeThickness = 0,
            BackgroundColor = Colors.Teal,
            Content = label,
        };

        border.BindingContextChanged += (_, _) =>
        {
            if (border.BindingContext is string key)
                roots[key] = border;
        };

        return border;
    });

    static async Task SettleAsync()
    {
        await RuntimeTestContext.FlushMainQueueAsync();
        await RuntimeTestContext.FlushMainQueueAsync();
        await Task.Delay(50);
    }

    static bool ColorsMatch(CGColor? cgColor, Color expected)
    {
        if (cgColor is null)
            return false;
        using var nsColor = NSColor.FromCGColor(cgColor);
        using var srgb = nsColor?.UsingColorSpace(NSColorSpace.SRGBColorSpace);
        if (srgb is null)
            return false;
        return Math.Abs(srgb.RedComponent - expected.Red) < 0.05 &&
               Math.Abs(srgb.GreenComponent - expected.Green) < 0.05 &&
               Math.Abs(srgb.BlueComponent - expected.Blue) < 0.05 &&
               Math.Abs(srgb.AlphaComponent - expected.Alpha) < 0.05;
    }

    static bool LayerHasNonExpectedTint(VisualElement view, Color expected)
    {
        if (view.Handler?.PlatformView is not NSView nsView || nsView.Layer?.BackgroundColor is not { } bg)
            return false;
        return !ColorsMatch(bg, expected);
    }

    static int AccessibilityIntValue(NSView view) =>
        view.AccessibilityValue is NSNumber num ? num.Int32Value : -1;

    protected override void Prepare(RuntimeTestContext context)
    {
        NSApplication.SharedApplication.ActivationPolicy = NSApplicationActivationPolicy.Regular;
    }

    static async Task SendClickAsync(NSView view, NSWindow window)
    {
        window.MakeKeyAndOrderFront(null);
#pragma warning disable CA1422
        NSApplication.SharedApplication.ActivateIgnoringOtherApps(true);
#pragma warning restore CA1422
        await RuntimeTestContext.FlushMainQueueAsync();

        var point = view.ConvertPointToView(
            new CGPoint(view.Bounds.X + view.Bounds.Width / 2, view.Bounds.Y + view.Bounds.Height / 2), null);
        var dispatched = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var monitor = NSEvent.AddLocalMonitorForEventsMatchingMask(NSEventMask.LeftMouseUp, mouseEvent =>
        {
            dispatched.TrySetResult();
            return mouseEvent;
        });

        try
        {
            var t = NSProcessInfo.ProcessInfo.SystemUptime;
#pragma warning disable CA1422
            using var downEvent = NSEvent.MouseEvent(
                NSEventType.LeftMouseDown, point, 0, t, window.WindowNumber, window.GraphicsContext,
                1, 1, 1);
            using var upEvent = NSEvent.MouseEvent(
                NSEventType.LeftMouseUp, point, 0, t + 0.02, window.WindowNumber, window.GraphicsContext,
                2, 1, 0);
#pragma warning restore CA1422
            NSApplication.SharedApplication.PostEvent(downEvent, false);
            NSApplication.SharedApplication.PostEvent(upEvent, false);
            await dispatched.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            NSEvent.RemoveMonitor(monitor);
        }
    }

    public override async Task RunAsync(RuntimeTestContext evidence, Window window)
    {
        await SettleAsync();
        var nativeWindow = (_nativeRb1.Handler?.PlatformView as NSView)?.Window
            ?? throw new InvalidOperationException("Window is not attached to AppKit.");

        var templatedButton = _templatedRb1.Handler?.PlatformView as NSButton;
        var templatedOk = templatedButton != null && templatedButton.Transparent && templatedButton.Subviews.Length > 0;
        var implicitTemplatedOk = _implicitStyledRb.Handler?.PlatformView is NSButton { Transparent: true } implicitBtn &&
                                  implicitBtn.Subviews.Length > 0;

        var indicatorPlatform = _indicatorView.Handler?.PlatformView as NSView
            ?? throw new InvalidOperationException("IndicatorView has no PlatformView.");
        var indicatorLayout = (_indicatorView as ITemplatedIndicatorView).IndicatorsLayoutOverride as Microsoft.Maui.Controls.Layout;
        var indicatorTemplatedOk = indicatorLayout != null &&
                                   indicatorPlatform.Subviews.Length == 1 &&
                                   indicatorLayout.Children.Count == 4;

        var headerFooterBaselineOk = _headerViewLabel.Text == "Initial Header" &&
                                     _footerTemplateLabel?.Text == "Initial Footer";

        var betaRoot = _vsmSingleRoots.GetValueOrDefault("Beta");
        var vsmInitialOk = betaRoot != null && betaRoot.BackgroundColor == VsmSelectedColor;

        if (!templatedOk || !implicitTemplatedOk || !indicatorTemplatedOk || !headerFooterBaselineOk || !vsmInitialOk)
        {
            evidence.WriteJson("results.json", new
            {
                baseline = true,
                templatedOk,
                implicitTemplatedOk,
                indicatorTemplatedOk,
                headerFooterBaselineOk,
                vsmInitialOk,
                headerText = _headerViewLabel.Text,
                footerText = _footerTemplateLabel?.Text,
                indicatorSubviewCount = indicatorPlatform.Subviews.Length,
                betaBackground = betaRoot?.BackgroundColor?.ToHex(),
            });
            evidence.Assert(!templatedOk && !indicatorTemplatedOk && !headerFooterBaselineOk && !vsmInitialOk,
                "Baseline reproduces pre-fix templated RadioButton, IndicatorTemplate, Header/Footer BindingContext, and CollectionView VSM regressions.",
                "templates-collection.baseline-regression");
            evidence.BaselineFailure("templates-collection.baseline-regression",
                "BASELINE_TEMPLATES_COLLECTION: templated RadioButton, IndicatorTemplate, Header/Footer BindingContext, or CollectionView VSM selection failed.");
            return;
        }

        // === Case 1: RadioButton ControlTemplate, Content, GroupName, VSM, NSButton Accessibility ===
        var nativeOk = _nativeRb1.Handler?.PlatformView is NSButton { Transparent: false, State: NSCellStateValue.On } &&
                       _nativeRb2.Handler?.PlatformView is NSButton { Transparent: false, State: NSCellStateValue.Off };
        evidence.Assert(nativeOk, "Untemplated RadioButton keeps native NSButton radio with Checked/Off state.", "radio.native");

        var rb1Root = (_templatedRb1 as IContentView).PresentedContent as Border;
        var rb2Root = (_templatedRb2 as IContentView).PresentedContent as Border;
        var initialTemplateOk = templatedOk && implicitTemplatedOk &&
                                rb1Root?.BackgroundColor == TemplateCheckedColor &&
                                rb2Root?.BackgroundColor == TemplateUncheckedColor;
        evidence.Assert(initialTemplateOk,
            "Templated RadioButton keeps NSButton PlatformView, renders explicit and implicit ControlTemplates, and sets Checked/Unchecked VSM states.",
            "radio.templated-initial");

        await SendClickAsync((NSView)_templatedRb2.Handler!.PlatformView!, nativeWindow);
        await SettleAsync();
        var clickedTemplateOk = _templatedRb2.IsChecked && !_templatedRb1.IsChecked &&
                                ((NSView)_templatedRb2.Handler!.PlatformView!).Frame.X > 0 &&
                                rb2Root?.BackgroundColor == TemplateCheckedColor &&
                                rb1Root?.BackgroundColor == TemplateUncheckedColor;
        evidence.Assert(clickedTemplateOk,
            "Clicking a templated RadioButton at a non-zero frame origin updates IsChecked, GroupName siblings, and Checked/Unchecked visual states.",
            "radio.templated-click-group");

        var rb1Ns = (NSButton)_templatedRb1.Handler!.PlatformView!;
        var rb2Ns = (NSButton)_templatedRb2.Handler!.PlatformView!;
        var a11yRoleAndValueOk = rb1Ns.AccessibilityRole == NSAccessibilityRoles.RadioButtonRole &&
                                 rb2Ns.AccessibilityRole == NSAccessibilityRoles.RadioButtonRole &&
                                 AccessibilityIntValue(rb2Ns) == 1 &&
                                 AccessibilityIntValue(rb1Ns) == 0;
        evidence.Assert(a11yRoleAndValueOk,
            "Templated RadioButton exposes RadioButton accessibility role and live AccessibilityValue from IsChecked.",
            "radio.accessibility-role-value");

        var pressAccepted = rb1Ns.AccessibilityPerformPress();
        await SettleAsync();
        var a11yPressOk = pressAccepted && _templatedRb1.IsChecked && !_templatedRb2.IsChecked &&
                          AccessibilityIntValue(rb1Ns) == 1 && AccessibilityIntValue(rb2Ns) == 0;
        _templatedRb2.IsEnabled = false;
        await SettleAsync();
        var disabledPressBlocked = !rb2Ns.AccessibilityPerformPress() && !_templatedRb2.IsChecked;
        _templatedRb2.IsEnabled = true;
        await SettleAsync();
        evidence.Assert(a11yPressOk && disabledPressBlocked,
            "Templated RadioButton AccessibilityPerformPress toggles IsChecked when enabled and ignores disabled buttons.",
            "radio.accessibility-press");

        var viewContentOk = _viewContentRb.Handler?.PlatformView is NSButton { Transparent: true } &&
                            _viewContentRb.ControlTemplate != null &&
                            (_viewContentRb as IContentView).PresentedContent != null;
        evidence.Assert(viewContentOk,
            "RadioButton with View Content renders using RadioButton.DefaultTemplate inside NSButton.",
            "radio.view-content");

        var otherTemplatedNs = (NSButton)_templatedOtherGroupRb.Handler!.PlatformView!;
        var templatedCrossGroupOk = _templatedOtherGroupRb.IsChecked && AccessibilityIntValue(otherTemplatedNs) == 1;
        evidence.Assert(templatedCrossGroupOk,
            "Templated RadioButtons sharing a superview in a different GroupName keep IsChecked and AccessibilityValue.",
            "radio.templated-cross-group");

        await SendClickAsync((NSView)_nativeRb2.Handler!.PlatformView!, nativeWindow);
        await SettleAsync();
        var nativeOtherNs = (NSButton)_nativeOtherGroupRb.Handler!.PlatformView!;
        var nativeCrossGroupOk = _nativeRb2.IsChecked && !_nativeRb1.IsChecked &&
                                 _nativeOtherGroupRb.IsChecked && nativeOtherNs.State == NSCellStateValue.On;
        evidence.Assert(nativeCrossGroupOk,
            "Untemplated NSButton radios sharing a superview in a different GroupName keep native Checked state on click.",
            "radio.native-cross-group");

        // View -> text releases the handler-injected DefaultTemplate and its presented content; text -> View re-applies it.
        var viewContentNs = (NSButton)_viewContentRb.Handler!.PlatformView!;
        var injectedRoot = (_viewContentRb as IContentView).PresentedContent as VisualElement;
        _viewContentRb.Content = "Plain text";
        await SettleAsync();
        evidence.Capture(nativeWindow, "radio-view-to-text.png");
        var viewToTextOk = injectedRoot?.Handler == null &&
                           _viewContentRb.ControlTemplate == null &&
                           viewContentNs is { Transparent: false, Title: "Plain text", State: NSCellStateValue.On };
        _viewContentRb.Content = new Label { Text = "View again" };
        await SettleAsync();
        var textToViewOk = viewContentNs.Transparent &&
                           _viewContentRb.ControlTemplate != null &&
                           (_viewContentRb as IContentView).PresentedContent is VisualElement { Handler: not null };
        // An app-assigned RadioButton.DefaultTemplate is the app's choice and must survive text content.
        _viewContentRb.ControlTemplate = RadioButton.DefaultTemplate;
        _viewContentRb.Content = "Explicit default";
        await SettleAsync();
        var explicitDefaultKeptOk = viewContentNs.Transparent &&
                                    ReferenceEquals(_viewContentRb.ControlTemplate, RadioButton.DefaultTemplate);
        evidence.Assert(viewToTextOk && textToViewOk && explicitDefaultKeptOk,
            "RadioButton View -> text clears the handler-injected default template and returns to the native NSButton radio; text -> View re-templates; an app-assigned DefaultTemplate is kept.",
            "radio.view-to-text");

        // An explicit ControlTemplate survives text content; swapping it disconnects the replaced template root.
        var explicitRoot = (_templatedOtherGroupRb as IContentView).PresentedContent as VisualElement;
        _templatedOtherGroupRb.Content = "Other text";
        await SettleAsync();
        var explicitKeptOk = otherTemplatedNs.Transparent &&
                             ReferenceEquals(_templatedOtherGroupRb.ControlTemplate, _cardTemplate) &&
                             ReferenceEquals((_templatedOtherGroupRb as IContentView).PresentedContent, explicitRoot) &&
                             explicitRoot?.Handler != null;
        _templatedOtherGroupRb.ControlTemplate = CreateCardRadioTemplate();
        await SettleAsync();
        var swappedRoot = (_templatedOtherGroupRb as IContentView).PresentedContent as VisualElement;
        var swapReleasedOk = explicitRoot?.Handler == null &&
                             swappedRoot is { Handler: not null } &&
                             !ReferenceEquals(swappedRoot, explicitRoot) &&
                             otherTemplatedNs.Subviews.Length == 1;
        evidence.Assert(explicitKeptOk && swapReleasedOk,
            "Explicit RadioButton ControlTemplate is kept for text content, and swapping it disconnects the previous template root's handler.",
            "radio.explicit-template-swap-release");
        evidence.Pass("radio-button-templates");

        // === Case 2: IndicatorView IndicatorTemplate A -> B -> null + same-length ItemsSource rebind ===
        var firstChild = indicatorLayout!.Children[0] as VisualElement;
        var secondChild = indicatorLayout.Children[1] as VisualElement;
        var indInitOk = indicatorTemplatedOk &&
                        firstChild?.WidthRequest == 24 &&
                        firstChild?.BackgroundColor == Colors.DodgerBlue &&
                        secondChild?.WidthRequest == 8 &&
                        secondChild?.BackgroundColor == Colors.Gray;
        evidence.Assert(indInitOk,
            "IndicatorView with IndicatorTemplate renders one templated view per item with Selected visual state and colors.",
            "indicator.template-initial");

        _indicatorView.Position = 2;
        _indicatorItems.Add("E");
        await SettleAsync();
        indicatorLayout = (_indicatorView as ITemplatedIndicatorView).IndicatorsLayoutOverride as Microsoft.Maui.Controls.Layout;
        var thirdChild = indicatorLayout?.Children.Count == 5 ? indicatorLayout.Children[2] as VisualElement : null;
        var prevChild = indicatorLayout?.Children.Count == 5 ? indicatorLayout.Children[0] as VisualElement : null;
        var indUpdatedOk = indicatorLayout?.Children.Count == 5 &&
                           thirdChild?.WidthRequest == 24 &&
                           thirdChild?.BackgroundColor == Colors.DodgerBlue &&
                           prevChild?.WidthRequest == 8 &&
                           prevChild?.BackgroundColor == Colors.Gray;
        evidence.Assert(indUpdatedOk,
            "IndicatorView updates templated children when Position and ItemsSource/Count change.",
            "indicator.template-position-count");

        var indicatorParent = (VerticalStackLayout)_indicatorView.Parent!;
        indicatorParent.Remove(_indicatorView);
        _indicatorView.Handler?.DisconnectHandler();
        await SettleAsync();
        indicatorParent.Add(_indicatorView);
        await SettleAsync();
        indicatorPlatform = _indicatorView.Handler?.PlatformView as NSView
            ?? throw new InvalidOperationException("Reconnected IndicatorView has no PlatformView.");
        _indicatorView.Position = 1;
        await SettleAsync();
        indicatorLayout = (_indicatorView as ITemplatedIndicatorView).IndicatorsLayoutOverride as Microsoft.Maui.Controls.Layout;
        var reconnectedItem1 = indicatorLayout?.Children.Count == 5 ? indicatorLayout.Children[1] as VisualElement : null;
        var reconnectedItem2 = indicatorLayout?.Children.Count == 5 ? indicatorLayout.Children[2] as VisualElement : null;
        var reconnectPositionOk = reconnectedItem1?.WidthRequest == 24 &&
                                  reconnectedItem1?.BackgroundColor == Colors.DodgerBlue &&
                                  reconnectedItem2?.WidthRequest == 8 &&
                                  reconnectedItem2?.BackgroundColor == Colors.Gray;
        evidence.Assert(reconnectPositionOk,
            "IndicatorView templated indicators continue restyling on Position changes after DisconnectHandler and reconnect.",
            "indicator.reconnect-position");
        _indicatorView.Position = 2;
        await SettleAsync();

        var replacementItems = new[] { "X1", "X2", "X3", "X4", "X5" };
        _indicatorView.ItemsSource = replacementItems;
        await SettleAsync();
        indicatorLayout = (_indicatorView as ITemplatedIndicatorView).IndicatorsLayoutOverride as Microsoft.Maui.Controls.Layout;
        var reboundContexts = indicatorLayout?.Children.OfType<BindableObject>().Select(c => c.BindingContext as string).ToArray();
        var rebindSameLengthOk = reboundContexts != null && reboundContexts.SequenceEqual(replacementItems);
        evidence.Assert(rebindSameLengthOk,
            "Replacing IndicatorView.ItemsSource with a different same-length list rebinds templated indicator BindingContexts.",
            "indicator.template-rebind-same-length");

        // Template A -> B -> null
        _indicatorView.IndicatorTemplate = _indicatorTemplateB;
        await SettleAsync();
        indicatorLayout = (_indicatorView as ITemplatedIndicatorView).IndicatorsLayoutOverride as Microsoft.Maui.Controls.Layout;
        var templateBOk = indicatorLayout?.Children.Count == 5 &&
                          (indicatorLayout.Children[0] as VisualElement)?.HeightRequest == 14;
        evidence.Assert(templateBOk,
            "Replacing IndicatorTemplate A with B swaps the hosted indicator layout immediately.",
            "indicator.template-a-to-b");

        _indicatorView.IndicatorTemplate = null;
        await SettleAsync();
        var nativeDotsOk = _indicatorView.IndicatorTemplate == null &&
                           (_indicatorView as ITemplatedIndicatorView).IndicatorsLayoutOverride == null &&
                           indicatorPlatform.Subviews.Length == 5 &&
                           ColorsMatch(indicatorPlatform.Subviews[2].Layer?.BackgroundColor, Colors.DodgerBlue) &&
                           ColorsMatch(indicatorPlatform.Subviews[0].Layer?.BackgroundColor, Colors.Gray);
        evidence.Assert(nativeDotsOk,
            "Clearing IndicatorTemplate after A -> B -> null removes the templated layout and restores native indicator dots.",
            "indicator.template-cleared");

        _indicatorView.Position = 4;
        await SettleAsync();
        var nativeMovedOk = ColorsMatch(indicatorPlatform.Subviews[4].Layer?.BackgroundColor, Colors.DodgerBlue) &&
                            ColorsMatch(indicatorPlatform.Subviews[2].Layer?.BackgroundColor, Colors.Gray);
        evidence.Assert(nativeMovedOk,
            "Restored native indicator dots update when Position changes.",
            "indicator.native-position-after-clear");

        // Rebind IndicatorViewHandler A -> B, then disconnect: neither A nor B triggers stale updates.
        var rebindColA = new ObservableCollection<string> { "A1", "A2" };
        var rebindColB = new ObservableCollection<string> { "B1", "B2", "B3" };
        var indA = new IndicatorView { ItemsSource = rebindColA };
        var indB = new IndicatorView { ItemsSource = rebindColB };
        var sharedIndHandler = new Microsoft.Maui.Platforms.MacOS.Handlers.IndicatorViewHandler();
        sharedIndHandler.SetMauiContext(_indicatorView.Handler!.MauiContext!);
        sharedIndHandler.SetVirtualView(indA);
        sharedIndHandler.SetVirtualView(indB);
        rebindColA.Add("A3");
        await SettleAsync();
        var pvB = ((IElementHandler)sharedIndHandler).PlatformView as NSView;
        var indCountAfterA = pvB != null && pvB.Subviews.Length == 3;
        ((IElementHandler)sharedIndHandler).DisconnectHandler();
        rebindColA.Add("A4");
        rebindColB.Add("B4");
        await SettleAsync();
        var indCountAfterDisconnect = ((IElementHandler)sharedIndHandler).PlatformView is null &&
                                      pvB != null && pvB.Subviews.Length == 0;
        evidence.Assert(indCountAfterA && indCountAfterDisconnect,
            "Rebinding IndicatorViewHandler A -> B and disconnecting unsubscribes both publishers cleanly.",
            "indicator.rebind-disconnect");

        // A custom IndicatorLayout (after IndicatorStackLayout was already used above) is hosted as-is, never
        // populated or reflected on; replacing it with a template again neutralizes only the outgoing layouts.
        var customItems = new ObservableCollection<string> { "C1", "C2", "C3" };
        var customIndicator = new IndicatorView
        {
            ItemsSource = customItems,
            IndicatorTemplate = _indicatorTemplateB,
            HorizontalOptions = LayoutOptions.Start,
        };
        indicatorParent.Add(customIndicator);
        await SettleAsync();
        var autoStackLayout = (customIndicator as ITemplatedIndicatorView).IndicatorsLayoutOverride as Microsoft.Maui.Controls.Layout;
        var customLayout = new HorizontalStackLayout { Spacing = 4 };
        for (var i = 0; i < 2; i++)
            customLayout.Add(new BoxView { WidthRequest = 10, HeightRequest = 10, Color = Colors.Orange });
        Exception? customLayoutError = null;
        var customHostedOk = false;
        var customUntouchedOk = false;
        var customReplacedOk = false;
        try
        {
            customIndicator.IndicatorLayout = customLayout;
            await SettleAsync();
            var customPlatform = customIndicator.Handler?.PlatformView as NSView;
            customHostedOk = autoStackLayout is { Handler: null } &&
                             autoStackLayout.Children.All(child => child.Handler == null) &&
                             customPlatform?.Subviews.Length == 1 &&
                             ReferenceEquals(customPlatform.Subviews[0], customLayout.Handler?.PlatformView);

            customItems.Add("C4");
            customIndicator.Position = 2;
            customIndicator.ItemsSource = new[] { "D1", "D2", "D3", "D4" };
            await SettleAsync();
            customUntouchedOk = customLayout.Children.Count == 2 &&
                                customLayout.Children.All(child => child is BoxView);

            customIndicator.IndicatorTemplate = new DataTemplate(() => new Border { WidthRequest = 6, HeightRequest = 6 });
            await SettleAsync();
            var replacement = (customIndicator as ITemplatedIndicatorView).IndicatorsLayoutOverride as Microsoft.Maui.Controls.Layout;
            customReplacedOk = customLayout.Handler == null &&
                               customLayout.Children.All(child => child.Handler == null) &&
                               replacement != null && !ReferenceEquals(replacement, customLayout) &&
                               replacement.Children.Count == 4 &&
                               (customIndicator.Handler?.PlatformView as NSView)?.Subviews.Length == 1;
        }
        catch (Exception ex)
        {
            customLayoutError = ex;
        }
        evidence.Assert(customLayoutError == null && customHostedOk && customUntouchedOk && customReplacedOk,
            $"Custom IndicatorLayout is hosted untouched across ItemsSource/Position changes and replaced cleanly by a new IndicatorTemplate ({customLayoutError?.GetType().Name ?? "no error"}).",
            "indicator.custom-layout");
        indicatorParent.Remove(customIndicator);
        customIndicator.Handler?.DisconnectHandler();
        await SettleAsync();
        evidence.Pass("indicator-view-template");

        // === Case 3: CollectionView Header & Footer BindingContext + dynamic size relayout ===
        var initialHfOk = _headerViewLabel.Text == "Initial Header" &&
                          _footerTemplateLabel?.Text == "Initial Footer";
        evidence.Assert(initialHfOk,
            "CollectionView Header view and FooterTemplate inherit initial CollectionView BindingContext.",
            "cv.header-footer-initial");

        _headerFooterCv.BindingContext = new HeaderFooterVm("Updated Header", "Updated Footer");
        await SettleAsync();
        var updatedHfOk = _headerViewLabel.Text == "Updated Header" &&
                          _footerTemplateLabel?.Text == "Updated Footer";
        evidence.Assert(updatedHfOk,
            "CollectionView Header view and FooterTemplate update when CollectionView BindingContext changes.",
            "cv.header-footer-updated");

        var rowYBefore = (_hfRowRoot?.Handler?.PlatformView as NSView)?.Frame.Y ?? -1;
        var headerHeightBefore = (_headerViewLabel.Handler?.PlatformView as NSView)?.Frame.Height ?? 0;
        _headerViewLabel.HeightRequest = 56;
        await SettleAsync();
        var headerHeightAfter = (_headerViewLabel.Handler?.PlatformView as NSView)?.Frame.Height ?? 0;
        var rowYAfter = (_hfRowRoot?.Handler?.PlatformView as NSView)?.Frame.Y ?? -1;
        var dynamicMeasureOk = headerHeightAfter > headerHeightBefore + 15 &&
                               rowYBefore >= 0 && rowYAfter > rowYBefore + 15;
        evidence.Assert(dynamicMeasureOk,
            "Dynamic MeasureInvalidated on a realized CollectionView header remeasures it and shifts adjacent rows.",
            "cv.dynamic-measure-invalidated");

        _headerFooterCv.HeaderTemplate = new DataTemplate(() =>
        {
            var l = new Label();
            l.SetBinding(Label.TextProperty, ".");
            return l;
        });
        _headerFooterCv.Header = "Explicit Header Model";
        await SettleAsync();
        var explicitHeaderLabel = ((IVisualTreeElement)_headerFooterCv).GetVisualChildren()
            .OfType<Label>()
            .FirstOrDefault(l => l.Text == "Explicit Header Model");
        evidence.Assert(explicitHeaderLabel != null,
            "CollectionView HeaderTemplate with explicit Header object binds to the Header object.",
            "cv.header-template-explicit");
        evidence.Pass("collection-view-header-footer-binding");

        // === Case 4: CollectionView Selection VSM, fixed-size SelectedItems, equal items, disable/re-enable, disconnect ===
        var alphaRoot = _vsmSingleRoots["Alpha"];
        evidence.Assert(betaRoot!.BackgroundColor == VsmSelectedColor &&
                        !LayerHasNonExpectedTint(betaRoot, VsmSelectedColor),
            "Programmatic SelectedItem applies Selected VSM state without native tint override.",
            "cv.vsm-programmatic");

        await SendClickAsync((NSView)alphaRoot.Handler!.PlatformView!, nativeWindow);
        await SettleAsync();
        var singleClickOk = Equals(_vsmSingleCv.SelectedItem, "Alpha") &&
                            alphaRoot.BackgroundColor == VsmSelectedColor &&
                            betaRoot.BackgroundColor == VsmNormalColor &&
                            !LayerHasNonExpectedTint(alphaRoot, VsmSelectedColor);
        evidence.Assert(singleClickOk,
            "Single-mode click selects clicked item with Selected VSM and returns previous item to Normal.",
            "cv.vsm-single-click");

        await SendClickAsync((NSView)alphaRoot.Handler!.PlatformView!, nativeWindow);
        await SettleAsync();
        var reclickOk = Equals(_vsmSingleCv.SelectedItem, "Alpha") &&
                        alphaRoot.BackgroundColor == VsmSelectedColor &&
                        !LayerHasNonExpectedTint(alphaRoot, VsmSelectedColor);
        evidence.Assert(reclickOk,
            "Re-clicking an already selected item preserves the template's Selected background without native tint override.",
            "cv.vsm-single-reclick");

        alphaRoot.IsEnabled = false;
        await SettleAsync();
        var disabledColorOk = alphaRoot.BackgroundColor == Colors.DarkGray;
        alphaRoot.IsEnabled = true;
        await SettleAsync();
        var reenabledSelectedOk = disabledColorOk && alphaRoot.BackgroundColor == VsmSelectedColor;
        evidence.Assert(reenabledSelectedOk,
            "Disabling and re-enabling a selected CollectionView item returns it to Selected VSM state.",
            "cv.vsm-disable-reenable");

        int multiChangedCount = 0;
        _vsmMultipleCv.SelectionChanged += (_, _) => multiChangedCount++;
        _vsmMultipleCv.SelectedItems = new object[] { "Beta" };
        await SettleAsync();
        multiChangedCount = 0;

        var mAlpha = _vsmMultipleRoots["Alpha"];
        var mBeta = _vsmMultipleRoots["Beta"];
        await SendClickAsync((NSView)mAlpha.Handler!.PlatformView!, nativeWindow);
        await SettleAsync();
        var afterFixedAdd = multiChangedCount == 1 &&
                            _vsmMultipleCv.SelectedItems.Contains("Alpha") &&
                            _vsmMultipleCv.SelectedItems.Contains("Beta") &&
                            mAlpha.BackgroundColor == VsmSelectedColor &&
                            mBeta.BackgroundColor == VsmSelectedColor;
        await SendClickAsync((NSView)mAlpha.Handler!.PlatformView!, nativeWindow);
        await SettleAsync();
        var afterFixedRemove = multiChangedCount == 2 &&
                               !_vsmMultipleCv.SelectedItems.Contains("Alpha") &&
                               _vsmMultipleCv.SelectedItems.Contains("Beta") &&
                               mAlpha.BackgroundColor == VsmNormalColor &&
                               mBeta.BackgroundColor == VsmSelectedColor;
        evidence.Assert(afterFixedAdd && afterFixedRemove,
            "Multiple-mode clicks normalize fixed-size SelectedItems arrays without throwing and raise one SelectionChanged per click.",
            "cv.vsm-multiple-fixed-array");

        var eq0 = _equalItemRoots[0];
        var eq1 = _equalItemRoots[1];
        await SendClickAsync((NSView)eq1.Handler!.PlatformView!, nativeWindow);
        await SettleAsync();
        var equalSingleOk = eq1.BackgroundColor == VsmSelectedColor && eq0.BackgroundColor == VsmNormalColor;
        _equalItemsCv.SelectionMode = SelectionMode.Multiple;
        await SettleAsync();
        await SendClickAsync((NSView)eq1.Handler!.PlatformView!, nativeWindow);
        await SettleAsync();
        var equalMultiFirstOk = eq1.BackgroundColor == VsmSelectedColor && eq0.BackgroundColor == VsmNormalColor;
        await SendClickAsync((NSView)eq0.Handler!.PlatformView!, nativeWindow);
        await SettleAsync();
        var equalMultiBothOk = eq0.BackgroundColor == VsmSelectedColor && eq1.BackgroundColor == VsmSelectedColor;
        await SendClickAsync((NSView)eq0.Handler!.PlatformView!, nativeWindow);
        await SettleAsync();
        var equalMultiDeselectOk = eq0.BackgroundColor == VsmNormalColor && eq1.BackgroundColor == VsmSelectedColor;
        evidence.Assert(equalSingleOk && equalMultiFirstOk && equalMultiBothOk && equalMultiDeselectOk,
            "Clicking equal items in Single and Multiple selection tracks the exact clicked row index.",
            "cv.vsm-equal-items");

        // Distinct objects A and B where A.Equals(B): select A, then programmatically assign SelectedItems = [B] -> B wins by reference.
        var eqObjA = new EqualByKey(1, "Same");
        var eqObjB = new EqualByKey(2, "Same");
        var eqObjRoots = new List<Border>();
        var eqObjCv = new CollectionView
        {
            HeightRequest = 64,
            SelectionMode = SelectionMode.Multiple,
            ItemsSource = new[] { eqObjA, eqObjB },
            ItemTemplate = CreateVsmItemTemplate(null, eqObjRoots),
        };
        var hostParent = (VerticalStackLayout)_equalItemsCv.Parent!;
        hostParent.Add(eqObjCv);
        await SettleAsync();
        var objRootA = eqObjRoots[0];
        var objRootB = eqObjRoots[1];
        eqObjCv.SelectedItems.Add(eqObjA);
        await SettleAsync();
        var selectedAFirst = objRootA.BackgroundColor == VsmSelectedColor && objRootB.BackgroundColor == VsmNormalColor;
        eqObjCv.SelectedItems = new object[] { eqObjB };
        await SettleAsync();
        var switchedToBByRef = objRootA.BackgroundColor == VsmNormalColor && objRootB.BackgroundColor == VsmSelectedColor;
        evidence.Assert(selectedAFirst && switchedToBByRef,
            "Programmatic SelectedItems prefers exact reference identity over value equality across distinct equal objects.",
            "cv.vsm-equal-distinct-objects");
        hostParent.Remove(eqObjCv);
        eqObjCv.Handler?.DisconnectHandler();
        await SettleAsync();

        var plainAlpha = _plainRoots["Alpha"];
        await SendClickAsync((NSView)plainAlpha.Handler!.PlatformView!, nativeWindow);
        await SettleAsync();
        var plainLayer = (plainAlpha.Handler!.PlatformView as NSView)?.Layer?.BackgroundColor;
        var plainSelectedHasTint = plainLayer is not null && !ColorsMatch(plainLayer, Colors.Teal);
        _plainCv.SelectedItem = null;
        await SettleAsync();
        var plainClearedLayer = (plainAlpha.Handler!.PlatformView as NSView)?.Layer?.BackgroundColor;
        var plainRestoredColor = plainClearedLayer is null || ColorsMatch(plainClearedLayer, Colors.Teal);
        evidence.Assert(plainSelectedHasTint && plainRestoredColor,
            "Template without Selected VSM background gets native selection tint when selected and removes tint when cleared.",
            "cv.plain-native-tint");

        // Rebind CollectionViewHandler A -> B, then disconnect: verify A and B no longer trigger old/disconnected handler.
        var rebindRootsA = new Dictionary<string, Border>();
        var rebindRootsB = new Dictionary<string, Border>();
        var cvA = new CollectionView
        {
            HeightRequest = 40,
            SelectionMode = SelectionMode.Single,
            ItemsSource = new[] { "A1" },
            ItemTemplate = CreateVsmItemTemplate(rebindRootsA),
        };
        var cvB = new CollectionView
        {
            HeightRequest = 40,
            SelectionMode = SelectionMode.Single,
            ItemsSource = new[] { "B1" },
            ItemTemplate = CreateVsmItemTemplate(rebindRootsB),
        };
        var sharedCvHandler = new Microsoft.Maui.Platforms.MacOS.Handlers.CollectionViewHandler();
        sharedCvHandler.SetMauiContext(_vsmSingleCv.Handler!.MauiContext!);
        sharedCvHandler.SetVirtualView(cvA);
        sharedCvHandler.PlatformArrange(new Rect(0, 0, 200, 40));
        cvA.SelectedItem = "A1";
        await SettleAsync();
        var aSelectedBeforeRebind = rebindRootsA.TryGetValue("A1", out var rA1) && rA1.BackgroundColor == VsmSelectedColor;
        sharedCvHandler.SetVirtualView(cvB);
        sharedCvHandler.PlatformArrange(new Rect(0, 0, 200, 40));
        await SettleAsync();
        var aLogicalChildrenCleared = ((IVisualTreeElement)cvA).GetVisualChildren().Count == 0;
        cvA.SelectedItem = null;
        cvB.SelectedItem = "B1";
        await SettleAsync();
        var bSelectedAfterRebind = rebindRootsB.TryGetValue("B1", out var rB1) && rB1.BackgroundColor == VsmSelectedColor;
        ((IElementHandler)sharedCvHandler).DisconnectHandler();
        cvA.SelectedItem = "A1";
        cvB.SelectedItem = null;
        await SettleAsync();
        var bUnchangedAfterDisconnect = rB1?.BackgroundColor == VsmSelectedColor &&
                                        ((IVisualTreeElement)cvB).GetVisualChildren().Count == 0;
        evidence.Assert(aSelectedBeforeRebind && aLogicalChildrenCleared && bSelectedAfterRebind && bUnchangedAfterDisconnect,
            "Rebinding CollectionViewHandler A -> B and disconnecting removes old logical children and unsubscribes stored publishers.",
            "cv.rebind-disconnect");

        // Queue a deferred MeasureInvalidated relayout right before DisconnectHandler to ensure no crash.
        plainAlpha.HeightRequest = 44;
        _plainCv.Handler?.DisconnectHandler();
        await SettleAsync();
        var logicalChildrenAfterDisconnect = ((IVisualTreeElement)_plainCv).GetVisualChildren().Count;
        evidence.Assert(logicalChildrenAfterDisconnect == 0,
            "DisconnectHandler removes realized CollectionView children from the logical tree and safely ignores pending relayouts.",
            "cv.disconnect-cleanup");
        evidence.Pass("collection-view-selection-vsm");

        // === Case 5: Recycled selection, header/footer scroll-out/back, header handler lifecycle, EmptyViewTemplate selector ===
        var recycleItems = new ObservableCollection<string>(Enumerable.Range(0, 40).Select(i => $"Item {i}"));
        var recycleRoots = new Dictionary<string, Border>();
        var createdRows = new List<Border>();
        var recycleHeader = new Label { HeightRequest = 30 };
        recycleHeader.SetBinding(Label.TextProperty, nameof(HeaderFooterVm.HeaderText));
        var footerLabels = new List<Label>();
        var recycleCv = new CollectionView
        {
            HeightRequest = 120,
            SelectionMode = SelectionMode.Single,
            BindingContext = new HeaderFooterVm("H1", "F1"),
            ItemsSource = recycleItems,
            SelectedItem = "Item 0",
            Header = recycleHeader,
            FooterTemplate = new DataTemplate(() =>
            {
                var label = new Label { HeightRequest = 30 };
                label.SetBinding(Label.TextProperty, nameof(HeaderFooterVm.FooterText));
                footerLabels.Add(label);
                return label;
            }),
            ItemTemplate = CreateVsmItemTemplate(recycleRoots, createdRows),
        };
        hostParent.Add(recycleCv);
        await SettleAsync();

        IReadOnlyList<IVisualTreeElement> RecycleChildren() => ((IVisualTreeElement)recycleCv).GetVisualChildren();
        bool RealizedRowsMatchSelection(string selected)
        {
            var rows = RecycleChildren().OfType<Border>().ToList();
            return rows.Count > 0 && rows.All(row =>
            {
                var isSelected = Equals(row.BindingContext, selected);
                var itemSelected = ReadIsItemSelected(row);
                return row.BackgroundColor == (isSelected ? VsmSelectedColor : VsmNormalColor) &&
                       (itemSelected is null || itemSelected == isSelected);
            });
        }

        var headerHandler = recycleHeader.Handler;
        var selectedTopRow = RecycleChildren().OfType<Border>().FirstOrDefault(row => Equals(row.BindingContext, "Item 0"));
        var recycleTopOk = recycleHeader.Text == "H1" && headerHandler != null &&
                           selectedTopRow != null && RealizedRowsMatchSelection("Item 0");
        await ScrollToEdgeAsync(recycleCv, bottom: true);
        // The row instance that was Selected for Item 0 must be reused for another item and show Normal.
        var recycledRowsOk = selectedTopRow != null &&
                             RecycleChildren().Contains(selectedTopRow) &&
                             !Equals(selectedTopRow.BindingContext, "Item 0") &&
                             createdRows.Count < recycleItems.Count &&
                             RecycleChildren().OfType<Border>().Any(row => Equals(row.BindingContext, "Item 39")) &&
                             RealizedRowsMatchSelection("Item 0");
        recycleCv.SelectedItem = "Item 38";
        await SettleAsync();
        evidence.Capture(nativeWindow, "recycled-bottom-selected.png");
        var selectedWhileScrolledOk = RealizedRowsMatchSelection("Item 38") &&
                                      RecycleChildren().OfType<Border>().Any(row => Equals(row.BindingContext, "Item 38"));

        var headerDetachedOk = !RecycleChildren().Contains(recycleHeader) &&
                               ReferenceEquals(recycleHeader.Handler, headerHandler);
        var firstFooterOk = footerLabels.Count >= 1 && footerLabels[^1].Text == "F1";
        recycleCv.BindingContext = new HeaderFooterVm("H2", "F2");
        await SettleAsync();
        var footerUpdatedOk = footerLabels[^1].Text == "F2";
        var scrolledOutFooter = footerLabels[^1];

        await ScrollToEdgeAsync(recycleCv, bottom: false);
        var scrolledBackRowsOk = RealizedRowsMatchSelection("Item 38") &&
                                 RecycleChildren().OfType<Border>().Any(row => Equals(row.BindingContext, "Item 0"));
        var headerBackOk = RecycleChildren().Contains(recycleHeader) &&
                           recycleHeader.Text == "H2" &&
                           ReferenceEquals(recycleHeader.Handler, headerHandler);
        evidence.Capture(nativeWindow, "recycled-top-header-rebound.png");
        var footerReleasedOk = scrolledOutFooter.Handler == null && !RecycleChildren().Contains(scrolledOutFooter);

        await ScrollToEdgeAsync(recycleCv, bottom: true);
        var footerRecreatedOk = footerLabels.Count >= 2 &&
                                !ReferenceEquals(footerLabels[^1], scrolledOutFooter) &&
                                footerLabels[^1].Text == "F2" && footerLabels[^1].Handler != null &&
                                footerLabels.Take(footerLabels.Count - 1).All(label => label.Handler == null);
        var bottomAgainRowsOk = RealizedRowsMatchSelection("Item 38");

        evidence.Assert(recycleTopOk && recycledRowsOk && selectedWhileScrolledOk && scrolledBackRowsOk && bottomAgainRowsOk,
            "Recycled CollectionView rows show Selected/Normal VSM (and IsItemSelected) for their current item after scrolling both ways.",
            "cv.recycled-selection");
        evidence.Assert(headerDetachedOk && firstFooterOk && footerUpdatedOk && headerBackOk && footerReleasedOk && footerRecreatedOk,
            "Header/Footer scrolled out and back track a BindingContext change; template footers are disconnected on scroll-out and the Header view keeps its handler.",
            "cv.header-footer-scroll-rebind");

        await ScrollToEdgeAsync(recycleCv, bottom: false);
        recycleItems.Add("Item 40");
        await SettleAsync();
        var headerKeptAcrossReloadOk = ReferenceEquals(recycleHeader.Handler, headerHandler) &&
                                       RecycleChildren().Contains(recycleHeader) &&
                                       (headerHandler?.PlatformView as NSView)?.Superview != null;
        var replacementHeader = new Label { Text = "Replacement header", HeightRequest = 30 };
        recycleCv.Header = replacementHeader;
        await SettleAsync();
        var headerReplacedOk = recycleHeader.Handler == null &&
                               replacementHeader.Handler != null &&
                               RecycleChildren().Contains(replacementHeader);
        evidence.Assert(headerKeptAcrossReloadOk && headerReplacedOk,
            "A Header view keeps its handler across collection changes and is disconnected once it is replaced.",
            "cv.header-handler-lifecycle");
        hostParent.Remove(recycleCv);
        recycleCv.Handler?.DisconnectHandler();
        await SettleAsync();

        var emptySelector = new EmptyViewSelector();
        var emptyCv = new CollectionView
        {
            HeightRequest = 60,
            ItemsSource = new ObservableCollection<string>(),
            EmptyView = "nothing-here",
            EmptyViewTemplate = emptySelector,
        };
        hostParent.Add(emptyCv);
        await SettleAsync();
        var emptyLabel = ((IVisualTreeElement)emptyCv).GetVisualChildren().OfType<Label>().FirstOrDefault();
        evidence.Assert(emptySelector.Calls > 0 && emptyLabel is { Text: "nothing-here", Handler: not null },
            "EmptyViewTemplate DataTemplateSelector resolves a template for the EmptyView object.",
            "cv.empty-view-template-selector");
        hostParent.Remove(emptyCv);
        emptyCv.Handler?.DisconnectHandler();
        await SettleAsync();
        evidence.Pass("collection-view-recycling-header-footer");

        evidence.WriteJson("results.json", new
        {
            radioNative = nativeOk,
            radioTemplatedInitial = initialTemplateOk,
            radioTemplatedClicked = clickedTemplateOk,
            radioA11yRoleValue = a11yRoleAndValueOk,
            radioA11yPress = a11yPressOk && disabledPressBlocked,
            radioViewContent = viewContentOk,
            radioTemplatedCrossGroup = templatedCrossGroupOk,
            radioNativeCrossGroup = nativeCrossGroupOk,
            radioViewToText = viewToTextOk && textToViewOk && explicitDefaultKeptOk,
            radioExplicitTemplateSwap = explicitKeptOk && swapReleasedOk,
            indicatorInit = indInitOk,
            indicatorUpdated = indUpdatedOk,
            indicatorReconnectPosition = reconnectPositionOk,
            indicatorRebindSameLength = rebindSameLengthOk,
            indicatorTemplateAToB = templateBOk,
            indicatorNativeRestored = nativeDotsOk,
            indicatorRebindDisconnect = indCountAfterA && indCountAfterDisconnect,
            indicatorCustomLayout = customLayoutError == null && customHostedOk && customUntouchedOk && customReplacedOk,
            headerFooterUpdated = updatedHfOk,
            dynamicMeasure = dynamicMeasureOk,
            vsmSingleReclick = reclickOk,
            vsmDisableReenable = reenabledSelectedOk,
            vsmMultipleFixedArray = afterFixedAdd && afterFixedRemove,
            vsmEqualItems = equalSingleOk && equalMultiFirstOk && equalMultiBothOk && equalMultiDeselectOk,
            vsmEqualDistinctObjects = selectedAFirst && switchedToBByRef,
            plainTint = plainSelectedHasTint && plainRestoredColor,
            cvRebindDisconnect = aSelectedBeforeRebind && aLogicalChildrenCleared && bSelectedAfterRebind && bUnchangedAfterDisconnect,
            disconnectCleaned = logicalChildrenAfterDisconnect == 0,
            recycledRowsCreated = createdRows.Count,
            recycledSelection = recycleTopOk && recycledRowsOk && selectedWhileScrolledOk && scrolledBackRowsOk && bottomAgainRowsOk,
            headerFooterScrollRebind = headerDetachedOk && footerUpdatedOk && headerBackOk && footerReleasedOk && footerRecreatedOk,
            headerHandlerLifecycle = headerKeptAcrossReloadOk && headerReplacedOk,
            emptyViewTemplateSelector = emptySelector.Calls,
        });
        evidence.Capture(nativeWindow, "final.png");
    }

    public override Window CreateWindow(IActivationState? activationState)
    {
        var cardTemplate = _cardTemplate = CreateCardRadioTemplate();

        _nativeRb1 = new RadioButton { Content = "Native A", GroupName = "native", IsChecked = true };
        _nativeRb2 = new RadioButton { Content = "Native B", GroupName = "native" };
        _nativeOtherGroupRb = new RadioButton { Content = "Other", GroupName = "nativeOther", IsChecked = true };

        _templatedRb1 = new RadioButton { Content = new Label { Text = "Card 1" }, GroupName = "cards", ControlTemplate = cardTemplate, IsChecked = true };
        _templatedRb2 = new RadioButton { Content = new Label { Text = "Card 2" }, GroupName = "cards", ControlTemplate = cardTemplate };
        _templatedOtherGroupRb = new RadioButton { Content = new Label { Text = "Other" }, GroupName = "otherCards", ControlTemplate = cardTemplate, IsChecked = true };

        var implicitContainer = new HorizontalStackLayout { Spacing = 8 };
        var implicitStyle = new Style(typeof(RadioButton));
        implicitStyle.Setters.Add(new Setter { Property = TemplatedView.ControlTemplateProperty, Value = cardTemplate });
        implicitContainer.Resources.Add(implicitStyle);
        _implicitStyledRb = new RadioButton { Content = new Label { Text = "Styled" }, GroupName = "styled", IsChecked = true };
        implicitContainer.Children.Add(_implicitStyledRb);

        _viewContentRb = new RadioButton
        {
            GroupName = "viewonly",
            IsChecked = true,
            Content = new HorizontalStackLayout { Spacing = 4, Children = { new Label { Text = "ViewContent" } } }
        };

        var indicatorTemplateA = new DataTemplate(() =>
        {
            var dot = new Border
            {
                WidthRequest = 8,
                HeightRequest = 8,
                Margin = new Thickness(2, 0),
                StrokeThickness = 0,
            };
            var group = new VisualStateGroup { Name = "CommonStates" };
            group.States.Add(new VisualState { Name = VisualStateManager.CommonStates.Normal });
            var selected = new VisualState { Name = VisualStateManager.CommonStates.Selected };
            selected.Setters.Add(new Setter { Property = VisualElement.WidthRequestProperty, Value = 24.0 });
            group.States.Add(selected);
            VisualStateManager.SetVisualStateGroups(dot, new VisualStateGroupList { group });
            return dot;
        });

        _indicatorTemplateB = new DataTemplate(() => new Border
        {
            WidthRequest = 14,
            HeightRequest = 14,
            Margin = new Thickness(2, 0),
            StrokeThickness = 0,
        });

        _indicatorItems = new ObservableCollection<string> { "A", "B", "C", "D" };
        _indicatorView = new IndicatorView
        {
            ItemsSource = _indicatorItems,
            Position = 0,
            IndicatorColor = Colors.Gray,
            SelectedIndicatorColor = Colors.DodgerBlue,
            IndicatorTemplate = indicatorTemplateA,
            HorizontalOptions = LayoutOptions.Start,
        };

        _headerViewLabel = new Label();
        _headerViewLabel.SetBinding(Label.TextProperty, nameof(HeaderFooterVm.HeaderText));
        _headerFooterCv = new CollectionView
        {
            HeightRequest = 120,
            BindingContext = new HeaderFooterVm("Initial Header", "Initial Footer"),
            ItemsSource = new[] { "Row 1" },
            Header = _headerViewLabel,
            FooterTemplate = new DataTemplate(() =>
            {
                var l = new Label();
                l.SetBinding(Label.TextProperty, nameof(HeaderFooterVm.FooterText));
                _footerTemplateLabel = l;
                return l;
            }),
            ItemTemplate = new DataTemplate(() =>
            {
                _hfRowRoot = new Border { Content = new Label { Text = "Item" } };
                return _hfRowRoot;
            }),
        };

        _vsmSingleCv = new CollectionView
        {
            HeightRequest = 96,
            SelectionMode = SelectionMode.Single,
            ItemsSource = new ObservableCollection<string> { "Alpha", "Beta", "Gamma" },
            SelectedItem = "Beta",
            ItemTemplate = CreateVsmItemTemplate(_vsmSingleRoots),
        };

        _vsmMultipleCv = new CollectionView
        {
            HeightRequest = 96,
            SelectionMode = SelectionMode.Multiple,
            ItemsSource = new ObservableCollection<string> { "Alpha", "Beta", "Gamma" },
            ItemTemplate = CreateVsmItemTemplate(_vsmMultipleRoots),
        };

        _equalItemsCv = new CollectionView
        {
            HeightRequest = 64,
            SelectionMode = SelectionMode.Single,
            ItemsSource = new ObservableCollection<string> { "Untitled", "Untitled" },
            ItemTemplate = CreateVsmItemTemplate(null, _equalItemRoots),
        };

        _plainCv = new CollectionView
        {
            HeightRequest = 36,
            SelectionMode = SelectionMode.Single,
            ItemsSource = new ObservableCollection<string> { "Alpha" },
            ItemTemplate = CreatePlainItemTemplate(_plainRoots),
        };

        var rootGrid = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) },
            RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto) },
            ColumnSpacing = 16,
            RowSpacing = 12,
        };

        rootGrid.Add(new VerticalStackLayout
        {
            Spacing = 8,
            Children =
            {
                new HorizontalStackLayout { Spacing = 8, Children = { _nativeRb1, _nativeRb2, _nativeOtherGroupRb } },
                new HorizontalStackLayout { Spacing = 8, Children = { _templatedRb1, _templatedRb2, _templatedOtherGroupRb } },
                implicitContainer,
                _viewContentRb,
                _indicatorView,
            }
        }, 0, 0);

        rootGrid.Add(_headerFooterCv, 1, 0);
        rootGrid.Add(new VerticalStackLayout { Spacing = 8, Children = { _vsmSingleCv, _equalItemsCv } }, 0, 1);
        rootGrid.Add(new VerticalStackLayout { Spacing = 8, Children = { _vsmMultipleCv, _plainCv } }, 1, 1);

        return new(new ContentPage
        {
            Padding = 16,
            Content = rootGrid,
        })
        {
            Title = "AppKit templates & collection regression",
            Width = 760,
            Height = 620,
        };
    }
}
