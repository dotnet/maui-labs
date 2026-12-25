using CoreGraphics;
using Foundation;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Handlers;
using Microsoft.Maui.Platforms.MacOS.Hosting;
using Microsoft.Maui.Platforms.MacOS.Platform;
using AppKit;

namespace Microsoft.Maui.Platforms.MacOS.Handlers;

/// <summary>
/// Flipped NSView used as NSWindow.ContentView so MAUI's top-left coordinate system works.
/// Also observes effective appearance changes to drive light/dark mode switching.
/// </summary>
internal class FlippedNSView : NSView
{
    public FlippedNSView()
    {
        WantsLayer = true;
        PostsFrameChangedNotifications = true;
    }

    public override bool IsFlipped => true;

    /// The MAUI content page hosted in this container, set when MapContent runs.
    internal WeakReference<IView>? ContentView { get; set; }

    /// The inline TitleBar host while this container shows one.
    internal MacOSTitleBarHost? TitleBarHost { get; set; }

    public override void SetFrameSize(CGSize newSize)
    {
        base.SetFrameSize(newSize);
        RelayoutContent();
    }

    public override void Layout()
    {
        base.Layout();
        RelayoutContent();
    }

    internal void RelayoutContent()
    {
        var size = Bounds.Size;
        if (size.Width <= 0 || size.Height <= 0)
            return;

        try
        {
            // An inline TitleBar spans the full width; the page takes what's left below it.
            if (TitleBarHost is { } host && host.Superview == this && host.Frame.Width != size.Width)
                host.Frame = new CGRect(0, 0, size.Width, host.Frame.Height);

            if (ContentView != null && ContentView.TryGetTarget(out var content))
            {
                var available = MacOSTitleBarReservation.GetAvailableBounds(this);
                content.Measure((double)available.Width, (double)available.Height);
                content.Arrange(new Graphics.Rect(0, (double)available.Y, (double)available.Width, (double)available.Height));
            }
        }
        catch (Exception ex)
        {
            // AppKit retries Layout() infinitely when exceptions propagate
            Console.Error.WriteLine($"[WindowContentView.RelayoutContent] {ex}");
        }
    }

    public override void ViewDidChangeEffectiveAppearance()
    {
        base.ViewDidChangeEffectiveAppearance();
        SyncUserAppTheme(EffectiveAppearance);
    }

    internal static void SyncUserAppTheme(NSAppearance appearance)
    {
        if (Application.Current is null)
            return;

        // Only call ThemeChanged() which updates PlatformAppTheme via AppInfo.RequestedTheme.
        // Do NOT set UserAppTheme — that's for programmatic overrides by the developer.
        (Application.Current as IApplication)?.ThemeChanged();
    }
}

/// <summary>
/// Delegates window close events back to the MAUI WindowHandler so that
/// closing via the red button properly fires IWindow.Destroying() and
/// removes the window from the tracked list.
/// </summary>
internal class MacOSWindowDelegate : NSWindowDelegate
{
    readonly WeakReference<WindowHandler> _handlerRef;

    public MacOSWindowDelegate(WindowHandler handler)
    {
        _handlerRef = new WeakReference<WindowHandler>(handler);
    }

    public override bool WindowShouldClose(NSObject sender)
    {
        return true;
    }

    public override void DidMove(NSNotification notification) => ReportFrame(notification);

    // A sheet attaches below a visible TitleBar; without one AppKit's position is kept.
    public override CGRect WillPositionSheet(NSWindow window, NSWindow sheet, CGRect usingRect) =>
        _handlerRef.TryGetTarget(out var handler) ? handler.PositionSheet(window, sheet, usingRect) : usingRect;

    public override void DidResize(NSNotification notification) => ReportFrame(notification);

    void ReportFrame(NSNotification notification)
    {
        if (notification.Object is NSWindow window && _handlerRef.TryGetTarget(out var handler))
            handler.ReportFrame(window);
    }

    public override void WillClose(NSNotification notification)
    {
        if (!_handlerRef.TryGetTarget(out var handler))
            return;

        var closedWindow = notification.Object as NSWindow;
        handler.OnWindowClosed(closedWindow);
    }
}

public partial class WindowHandler : ElementHandler<IWindow, NSWindow>
{
    public static readonly IPropertyMapper<IWindow, WindowHandler> Mapper =
        new PropertyMapper<IWindow, WindowHandler>(ElementMapper)
        {
            [nameof(IWindow.Title)] = MapTitle,
            [nameof(IWindow.Content)] = MapContent,
            [nameof(IWindow.Width)] = MapSize,
            [nameof(IWindow.Height)] = MapSize,
            [nameof(IWindow.X)] = MapPosition,
            [nameof(IWindow.Y)] = MapPosition,
            [nameof(IWindow.MinimumWidth)] = MapMinMaxSize,
            [nameof(IWindow.MinimumHeight)] = MapMinMaxSize,
            [nameof(IWindow.MaximumWidth)] = MapMinMaxSize,
            [nameof(IWindow.MaximumHeight)] = MapMinMaxSize,
            [MacOSWindow.TitlebarStyleProperty.PropertyName] = MapTitlebarStyle,
            [MacOSWindow.TitlebarTransparentProperty.PropertyName] = MapTitlebarTransparent,
            [MacOSWindow.TitleVisibilityProperty.PropertyName] = MapTitleVisibility,
            [MacOSWindow.FullSizeContentViewProperty.PropertyName] = MapFullSizeContentView,
            [MacOSWindow.TitlebarSeparatorStyleProperty.PropertyName] = MapTitlebarSeparatorStyle,
            // IWindow.TitleBar only exists on Windows and Mac Catalyst, so this keys on the Controls property.
            [nameof(Window.TitleBar)] = MapTitleBar,
        };

    FlippedNSView? _contentContainer;
    MacOSToolbarManager? _toolbarManager;
    MacOSModalManager? _modalManager;
    MacOSWindowDelegate? _windowDelegate;
    MacOSFocusTracker? _focusTracker;
    MacOSTitleBarController? _titleBarController;
    bool _reportFrame;
    readonly WindowCloseCoordinator _closeCoordinator = new();
    static int _windowCascadeOffset;

    public WindowHandler() : base(Mapper)
    {
    }

    internal MacOSModalManager? ModalManager => _modalManager;

    internal MacOSTitleBarController? TitleBarController => _titleBarController;

    internal MacOSToolbarManager? TitleBarToolbarManager => _toolbarManager;

    /// The plain root's container while it is the window's content; null for a split (sidebar) root.
    internal NSView? TitleBarInlineContainer =>
        PlatformView is { ContentViewController: null } window && _contentContainer != null &&
        window.ContentView == _contentContainer ? _contentContainer : null;

    internal NSView? RootPageView =>
        (((IElementHandler)this).VirtualView as IWindow)?.Content?.Handler?.PlatformView as NSView;

    internal void StartReportingFrame()
    {
        if (((IElementHandler)this).PlatformView is not NSWindow window || _windowDelegate is null)
            return;

        // Initial size and position mappings must run before publishing the native frame.
        _reportFrame = true;
        ReportFrame(window);
    }

    internal void ReportFrame(NSWindow platformWindow)
    {
        if (!_reportFrame || platformWindow != PlatformView)
            return;

        var frame = platformWindow.Frame;
        VirtualView.FrameChanged(new Graphics.Rect(frame.X, PrimaryScreenTop(platformWindow) - frame.GetMaxY(),
            frame.Width, frame.Height));
    }

    static nfloat PrimaryScreenTop(NSWindow window) =>
        (NSScreen.Screens.FirstOrDefault() ?? window.Screen ?? NSScreen.MainScreen)?.Frame.GetMaxY()
        ?? window.Frame.GetMaxY();

    /// <summary>
    /// Called when the NSWindow is closed or the application terminates.
    /// Fires IWindow.Destroying() and removes the window from the tracked list.
    /// </summary>
    internal void OnWindowClosed(NSWindow? closedNsWindow)
    {
        if (!_closeCoordinator.ShouldHandleClose(this, closedNsWindow))
            return;

        DisposeTitleBar();
        DetachToolbar();
        StopReportingFrame(closedNsWindow ?? ((IElementHandler)this).PlatformView as NSWindow);
        var macApp = IPlatformApplication.Current as MacOSMauiApplication;
        if (_closeCoordinator.Close(this, window => macApp?.RemoveWindow(window)))
        {
            if (macApp is { IsTerminating: false })
            {
                // Re-activate the next remaining window so it regains key status
                foreach (var w in macApp.Windows)
                {
                    if (w.Handler?.PlatformView is NSWindow nsWin && nsWin != closedNsWindow && nsWin.IsVisible)
                    {
                        nsWin.MakeKeyAndOrderFront(null);
                        break;
                    }
                }
            }
        }

        UnsubscribeModalEvents();
        UnsubscribePageChanges();
    }

    protected override void DisconnectHandler(NSWindow platformView)
    {
        DisposeTitleBar();
        DetachToolbar();
        StopReportingFrame(platformView);
        _focusTracker?.Dispose();
        _focusTracker = null;

        UnsubscribeModalEvents();
        UnsubscribePageChanges();
        _observedContent = null;
        // MAUI only disconnects the window handler when a window is destroyed. Disconnect the root
        // page shown in this window too, so handlers such as Shell release native observers and chrome.
        if (((IElementHandler)this).VirtualView is IWindow { Content.Handler: { } contentHandler } &&
            contentHandler.PlatformView is NSView { Window: var contentWindow } &&
            (contentWindow == null || contentWindow == platformView))
            contentHandler.DisconnectHandler();
        if (_contentContainer != null)
        {
            _contentContainer.ContentView = null;
            foreach (var subview in _contentContainer.Subviews)
                subview.RemoveFromSuperview();
        }

        if (((IElementHandler)this).VirtualView is IWindow window &&
            IPlatformApplication.Current is MacOSMauiApplication macApp)
            macApp.RemoveWindow(window);

        base.DisconnectHandler(platformView);
    }

    void DisposeTitleBar()
    {
        _titleBarController?.Dispose();
        _titleBarController = null;
        if (_contentContainer != null)
            _contentContainer.TitleBarHost = null;
    }

    void DetachToolbar()
    {
        _toolbarManager?.Detach();
        _toolbarManager = null;
    }

    void StopReportingFrame(NSWindow? platformView)
    {
        _reportFrame = false;
        if (platformView is not null && platformView.Delegate == _windowDelegate)
            platformView.Delegate = null;
        _windowDelegate = null;
    }

    protected override NSWindow CreatePlatformElement()
    {
        var style = NSWindowStyle.Titled | NSWindowStyle.Closable | NSWindowStyle.Resizable | NSWindowStyle.Miniaturizable;

        // FullSizeContentView lets content extend behind the titlebar (edge-to-edge).
        // Default is true; set MacOSWindow.FullSizeContentView to false to keep content below titlebar.
        bool fullSizeContent = true;
        if (VirtualView is Window w)
            fullSizeContent = MacOSWindow.GetFullSizeContentView(w);
        if (fullSizeContent)
            style |= NSWindowStyle.FullSizeContentView;

        var window = new NSWindow(
            new CGRect(0, 0, 1280, 720),
            style,
            NSBackingStore.Buffered,
            false);

        window.Center();
        window.ReleaseWhenClosed(false);

        // Cascade additional windows so they don't stack on top of each other
        if (_windowCascadeOffset > 0)
        {
            var origin = window.Frame.Location;
            window.SetFrameOrigin(new CGPoint(origin.X + 20 * _windowCascadeOffset, origin.Y - 20 * _windowCascadeOffset));
        }
        _windowCascadeOffset++;

        window.ToolbarStyle = (NSWindowToolbarStyle)(int)MacOSWindow.GetTitlebarStyle((BindableObject)VirtualView);
        window.TitleVisibility = (NSWindowTitleVisibility)(int)MacOSWindow.GetTitleVisibility((BindableObject)VirtualView);
        window.TitlebarAppearsTransparent = MacOSWindow.GetTitlebarTransparent((BindableObject)VirtualView);

        // Use a flipped NSView as ContentView so subviews use top-left origin
        _contentContainer = new FlippedNSView();
        window.ContentView = _contentContainer;

        // Attach the toolbar manager
        _toolbarManager = new MacOSToolbarManager();
        _toolbarManager.AttachToWindow(window);

        // Create the modal manager
        _modalManager = new MacOSModalManager(_contentContainer, window);

        // Keep IView.IsFocused (Focused/Unfocused events, Focused visual state) in step with the first responder
        _focusTracker = new MacOSFocusTracker(window);

        // Set the window delegate to handle close events
        _windowDelegate = new MacOSWindowDelegate(this);
        window.Delegate = _windowDelegate;

        window.MakeKeyAndOrderFront(null);

        // Set the initial theme from the window's effective appearance
        FlippedNSView.SyncUserAppTheme(window.EffectiveAppearance);

        return window;
    }

    public static void MapTitle(WindowHandler handler, IWindow window)
    {
        if (handler.PlatformView != null)
            handler.PlatformView.Title = window.Title ?? string.Empty;
    }

    public static void MapContent(WindowHandler handler, IWindow window)
    {
        if (handler.MauiContext == null || window.Content == null)
            return;

        var page = window.Content;
        var pageHandler = page.ToHandler(handler.MauiContext);
        var pageView = pageHandler.ToPlatformView();

        Console.WriteLine($"[WindowHandler.MapContent] page={page.GetType().Name}, handler={pageHandler.GetType().Name}");

        // Shell or FlyoutPage with NSSplitViewController: set as window's contentViewController
        // so the system provides proper sidebar titlebar integration (traffic lights
        // inside the sidebar, behind-window vibrancy, inset rounded corners).
        NSSplitViewController? splitVC = null;
        if (page is Shell && pageHandler is ShellHandler shellHandler)
            splitVC = shellHandler.SplitViewController;
        else if (page is FlyoutPage && pageHandler is FlyoutPageHandler flyoutHandler)
            splitVC = flyoutHandler.PlatformView.SplitViewController;
        else if (page is FlyoutPage && pageHandler is NativeSidebarFlyoutPageHandler nativeHandler)
            splitVC = nativeHandler.SplitViewController;

        if (splitVC != null)
        {
            // Preserve the window frame — setting contentViewController can resize it
            var savedFrame = handler.PlatformView.Frame;

            handler.PlatformView.ContentViewController = splitVC;

            // Restore the original window frame
            handler.PlatformView.SetFrame(savedFrame, true);

            // Sidebar requires Unified toolbar style for proper titlebar integration.
            if (handler.PlatformView.ToolbarStyle == NSWindowToolbarStyle.Automatic)
                handler.PlatformView.ToolbarStyle = NSWindowToolbarStyle.Unified;

            // Re-attach the toolbar AFTER setting contentViewController so the system
            // recalculates titlebar integration with the NSSplitViewController sidebar.
            var toolbar = handler.PlatformView.Toolbar;
            handler.PlatformView.Toolbar = null;
            handler.PlatformView.Toolbar = toolbar;

            // Pass the split view to the toolbar manager for NSTrackingSeparatorToolbarItem
            handler._toolbarManager?.SetSplitView(splitVC.SplitView);

            // Recreate modal manager with the new content view
            var contentView = handler.PlatformView.ContentView;
            if (contentView != null)
            {
                handler._modalManager?.ClearModalStack();
                handler._modalManager = new MacOSModalManager(contentView, handler.PlatformView);
            }

            handler.SubscribeModalEvents(window);
            handler.ObservePageChanges(page);
            handler.RefreshToolbar();
            handler._titleBarController?.Update();
            return;
        }

        if (handler._contentContainer != null)
        {
            handler.RestorePlainRoot();

            // An inline TitleBar stays in place, so the new page is measured below it from the start.
            var titleBarHost = handler._contentContainer.TitleBarHost;
            foreach (var subview in handler._contentContainer.Subviews)
            {
                if (subview != titleBarHost)
                    subview.RemoveFromSuperview();
            }

            // With a visible TitleBar the page is measured and arranged below it; otherwise at the full bounds.
            var available = MacOSTitleBarReservation.GetAvailableBounds(handler._contentContainer);
            pageView.SetLayoutFrame(available);
            pageView.AutoresizingMask = NSViewResizingMask.WidthSizable | NSViewResizingMask.HeightSizable;
            if (titleBarHost?.Superview == handler._contentContainer)
                handler._contentContainer.AddSubview(pageView, NSWindowOrderingMode.Below, titleBarHost);
            else
                handler._contentContainer.AddSubview(pageView);
            handler._contentContainer.ContentView = new WeakReference<IView>(page);

            // Measure and arrange the content so handlers like Shell can set up layout
            if (available.Width > 0 && available.Height > 0)
            {
                page.Measure((double)available.Width, (double)available.Height);
                page.Arrange(new Graphics.Rect(0, (double)available.Y, (double)available.Width, (double)available.Height));
            }
        }

        // Subscribe to modal events on the Window
        handler.SubscribeModalEvents(window);

        // Subscribe to page-level navigation events so toolbar refreshes on every page change
        handler.ObservePageChanges(page);
        handler.RefreshToolbar();
        if (handler._titleBarController is { } titleBar)
        {
            // The toolbar of the new page decides the mode; lay the page out for the resulting reservation.
            titleBar.Update();
            handler._contentContainer?.RelayoutContent();
        }
    }

    /// <summary>
    /// A split (sidebar) root replaced the window's content view with its own controller. Switching back to a plain
    /// root has to install the plain container again, drop the split view's toolbar integration and move the modal
    /// manager back to the plain container.
    /// </summary>
    void RestorePlainRoot()
    {
        if (PlatformView is not { } nsWindow || _contentContainer == null ||
            (nsWindow.ContentViewController == null && nsWindow.ContentView == _contentContainer))
            return;

        var savedFrame = nsWindow.Frame;
        _modalManager?.ClearModalStack();
        // The binding rejects null, but AppKit takes nil to drop the controller.
        SetContentViewControllerNil(nsWindow.Handle, ObjCRuntime.Selector.GetHandle("setContentViewController:"), IntPtr.Zero);
        nsWindow.ContentView = _contentContainer;
        nsWindow.SetFrame(savedFrame, true);
        _toolbarManager?.SetSplitView(null);
        _modalManager = new MacOSModalManager(_contentContainer, nsWindow);
    }

    [System.Runtime.InteropServices.DllImport(ObjCRuntime.Constants.ObjectiveCLibrary, EntryPoint = "objc_msgSend")]
    static extern void SetContentViewControllerNil(IntPtr receiver, IntPtr selector, IntPtr controller);

    public static void MapTitleBar(WindowHandler handler, IWindow window)
    {
        if (handler.MauiContext == null || handler.PlatformView == null)
            return;

        var titleBar = (window as Window)?.TitleBar as IView;
        // A window that never had a TitleBar keeps no controller, so nothing about it changes.
        if (titleBar == null && handler._titleBarController == null)
            return;

        handler._titleBarController ??= new MacOSTitleBarController(handler, handler.PlatformView);
        handler._titleBarController.SetTitleBar(titleBar, window as Window, handler.MauiContext);
        if (handler._contentContainer != null)
            handler._contentContainer.TitleBarHost = handler._titleBarController.Host;
    }

    bool IsTitleBarInline => _titleBarController?.Placement == MacOSTitleBarPlacement.Inline;

    /// <summary>Applies the chrome an inline TitleBar needs, or restores the window's own settings.</summary>
    internal void ApplyTitleBarChrome()
    {
        if (((IElementHandler)this).VirtualView is not IWindow window || PlatformView is not { } nsWindow)
            return;

        // Changing FullSizeContentView makes AppKit keep the content size, not the window frame; a mode switch
        // must not move or resize the window.
        var frame = nsWindow.Frame;
        MapFullSizeContentView(this, window);
        MapTitlebarTransparent(this, window);
        MapTitleVisibility(this, window);
        MapTitlebarSeparatorStyle(this, window);
        if (nsWindow.Frame != frame && !nsWindow.StyleMask.HasFlag(NSWindowStyle.FullScreenWindow))
            nsWindow.SetFrame(frame, true);
    }

    /// <summary>Lays out everything that depends on the strip a TitleBar reserves.</summary>
    internal void OnTitleBarReservationChanged()
    {
        if (_contentContainer != null && PlatformView?.ContentView == _contentContainer)
            _contentContainer.RelayoutContent();

        switch ((((IElementHandler)this).VirtualView as IWindow)?.Content?.Handler)
        {
            case ShellHandler shell:
                shell.RelayoutForTitleBar();
                break;
            case FlyoutPageHandler flyout:
                flyout.PlatformView.RelayoutDetail();
                break;
            case NativeSidebarFlyoutPageHandler nativeFlyout:
                nativeFlyout.RelayoutDetail();
                break;
        }

        _modalManager?.LayoutAllModals();
        KeepAttachedSheetBelowTitleBar();
    }

    NSWindow? _positionedSheet;
    // The attached sheet's own position, as a distance from the window top, before any TitleBar moved it; -1 when
    // it hasn't been moved yet.
    nfloat _sheetNaturalTop = -1;
    // The attached sheet's own height, kept while a TitleBar shortens it to fit below the reservation.
    nfloat _sheetNaturalHeight = -1;

    internal CGRect PositionSheet(NSWindow window, NSWindow sheet, CGRect usingRect)
    {
        if (MacOSTitleBarReservation.GetEdgeInWindow(window) is not { } edge)
        {
            // AppKit's own position (e.g. after a resize) is the sheet's natural one from now on.
            if (sheet == _positionedSheet)
                _sheetNaturalTop = -1;
            return usingRect;
        }

        // Read the sheet's own height before it attaches: some macOS versions (27.0) shorten a sheet that is moved
        // down to fit the screen, and that height must not become the one it gets back.
        if (sheet != _positionedSheet)
            _sheetNaturalHeight = sheet.Frame.Height > 0 ? sheet.Frame.Height : -1;
        _positionedSheet = sheet;
        if (edge >= usingRect.Y)
        {
            _sheetNaturalTop = -1;
            return usingRect;
        }

        _sheetNaturalTop = window.Frame.Height - usingRect.Y;
        // Fit a sheet taller than the space below the TitleBar once AppKit has placed it.
        NSApplication.SharedApplication.BeginInvokeOnMainThread(KeepAttachedSheetBelowTitleBar);
        return new CGRect(usingRect.X, edge, usingRect.Width, usingRect.Height);
    }

    // AppKit asks WillPositionSheet only when a sheet opens or the window resizes, so an open sheet follows the
    // TitleBar here: below it while it is taller than the sheet's own position, back there when it shrinks or goes.
    void KeepAttachedSheetBelowTitleBar()
    {
        if (PlatformView is not { AttachedSheet: { } sheet } window)
        {
            _positionedSheet = null;
            return;
        }

        var currentTop = window.Frame.GetMaxY() - sheet.Frame.GetMaxY();
        if (sheet != _positionedSheet)
        {
            _positionedSheet = sheet;
            _sheetNaturalTop = -1;
            _sheetNaturalHeight = -1;
        }
        // Not moved yet, so where it is now is where AppKit put it.
        if (_sheetNaturalTop < 0)
            _sheetNaturalTop = currentTop;
        if (_sheetNaturalHeight < 0)
            _sheetNaturalHeight = sheet.Frame.Height;

        var reservedTop = MacOSTitleBarReservation.GetEdgeInWindow(window) is { } edge ? window.Frame.Height - edge : 0;
        var desiredTop = (nfloat)Math.Max((double)_sheetNaturalTop, (double)reservedTop);
        // While the TitleBar pushes it down the sheet keeps to the window; otherwise it has its own height again.
        var desiredHeight = reservedTop > _sheetNaturalTop
            ? (nfloat)Math.Max(1, Math.Min((double)_sheetNaturalHeight, (double)(window.Frame.Height - desiredTop)))
            : _sheetNaturalHeight;
        if (Math.Abs((double)(desiredTop - currentTop)) > 0.5 || Math.Abs((double)(desiredHeight - sheet.Frame.Height)) > 0.5)
        {
            sheet.SetFrame(new CGRect(sheet.Frame.X, window.Frame.GetMaxY() - desiredTop - desiredHeight,
                sheet.Frame.Width, desiredHeight), true);
        }
    }

    public static void MapSize(WindowHandler handler, IWindow window)
    {
        if (handler.PlatformView == null)
            return;

        var width = window.Width >= 0 ? window.Width : handler.PlatformView.Frame.Width;
        var height = window.Height >= 0 ? window.Height : handler.PlatformView.Frame.Height;
        var frame = handler.PlatformView.Frame;
        // NSWindow origin is bottom-left; keep the top-left corner stable
        var newY = frame.Y + frame.Height - (nfloat)height;
        handler.PlatformView.SetFrame(new CGRect(frame.X, newY, (nfloat)width, (nfloat)height), true);
    }

    public static void MapPosition(WindowHandler handler, IWindow window)
    {
        if (handler.PlatformView is not { } platformWindow)
            return;

        var frame = platformWindow.Frame;
        var x = double.IsFinite(window.X) ? (nfloat)window.X : frame.X;
        var y = double.IsFinite(window.Y) ? PrimaryScreenTop(platformWindow) - (nfloat)window.Y - frame.Height : frame.Y;
        var origin = new CGPoint(x, y);
        if (frame.Location != origin)
            platformWindow.SetFrameOrigin(origin);
    }

    void ObservePageChanges(IView content)
    {
        // Unsubscribe previous
        UnsubscribePageChanges();
        _observedContent = content;

        SubscribePageChanges(content);
    }

    IView? _observedContent;
    readonly List<(object source, string eventName)> _subscriptions = new();

    void SubscribePageChanges(IView? view)
    {
        switch (view)
        {
            case Shell shell:
                shell.Navigated += OnShellNavigated;
                _subscriptions.Add((shell, "Navigated"));
                break;

            case TabbedPage tabbed:
                tabbed.CurrentPageChanged += OnCurrentPageChanged;
                _subscriptions.Add((tabbed, nameof(TabbedPage.CurrentPageChanged)));
                SubscribePageChanges((IView?)tabbed.CurrentPage);
                break;

            case NavigationPage nav:
                nav.Pushed += OnNavigationChanged;
                nav.Popped += OnNavigationChanged;
                // PopToRootAsync raises PoppedToRoot, not Popped.
                nav.PoppedToRoot += OnNavigationChanged;
                _subscriptions.Add((nav, "Pushed"));
                _subscriptions.Add((nav, "Popped"));
                _subscriptions.Add((nav, "PoppedToRoot"));
                SubscribePageChanges((IView?)nav.CurrentPage);
                break;

            case FlyoutPage flyout:
                flyout.PropertyChanged += OnFlyoutPropertyChanged;
                _subscriptions.Add((flyout, "PropertyChanged"));
                SubscribePageChanges((IView?)flyout.Detail);
                break;
        }
    }

    void UnsubscribePageChanges()
    {
        foreach (var (source, eventName) in _subscriptions)
        {
            switch (source)
            {
                case Shell shell:
                    shell.Navigated -= OnShellNavigated;
                    break;
                case TabbedPage tabbed:
                    tabbed.CurrentPageChanged -= OnCurrentPageChanged;
                    break;
                case NavigationPage nav:
                    nav.Pushed -= OnNavigationChanged;
                    nav.Popped -= OnNavigationChanged;
                    nav.PoppedToRoot -= OnNavigationChanged;
                    break;
                case FlyoutPage flyout:
                    flyout.PropertyChanged -= OnFlyoutPropertyChanged;
                    break;
            }
        }
        _subscriptions.Clear();
    }

    void OnCurrentPageChanged(object? sender, EventArgs e)
    {
        // Tab changed — resubscribe to the new branch and refresh
        if (_observedContent != null)
            ObservePageChanges(_observedContent);
        RefreshToolbar();
    }

    void OnNavigationChanged(object? sender, NavigationEventArgs e)
    {
        // Push/pop — resubscribe and refresh
        if (_observedContent != null)
            ObservePageChanges(_observedContent);
        RefreshToolbar();
    }

    void OnShellNavigated(object? sender, ShellNavigatedEventArgs e)
    {
        // Shell navigation (GoToAsync, push, pop, sidebar) — refresh toolbar
        if (_observedContent != null)
            ObservePageChanges(_observedContent);
        RefreshToolbar();
    }

    void OnFlyoutPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FlyoutPage.Detail))
        {
            if (_observedContent != null)
                ObservePageChanges(_observedContent);
            RefreshToolbar();
        }
    }

    internal void RefreshToolbar()
    {
        if (_toolbarManager == null || _observedContent == null)
            return;

        var page = FindCurrentPage(_observedContent);
        _toolbarManager.SetPage(page);
    }

    /// <summary>
    /// Walks through navigation containers to find the currently visible content page.
    /// </summary>
    static Page? FindCurrentPage(IView? view)
    {
        return view switch
        {
            Shell shell => GetShellVisiblePage(shell),
            FlyoutPage flyout => FindCurrentPage((IView?)flyout.Detail),
            TabbedPage tabbed => FindCurrentPage((IView?)tabbed.CurrentPage),
            NavigationPage nav => FindCurrentPage((IView?)nav.CurrentPage),
            Page page => page,
            _ => null,
        };
    }

    static Page? GetShellVisiblePage(Shell shell)
    {
        // Check for pushed pages on the ShellSection navigation stack
        if (shell.CurrentItem?.CurrentItem is ShellSection section)
        {
            var navStack = section.Navigation?.NavigationStack;
            if (navStack != null && navStack.Count > 1)
                return navStack[^1];
        }
        return shell.CurrentPage;
    }

    public static void MapTitlebarStyle(WindowHandler handler, IWindow window)
    {
        if (handler.PlatformView == null || window is not BindableObject bo)
            return;

        handler.PlatformView.ToolbarStyle = (NSWindowToolbarStyle)(int)MacOSWindow.GetTitlebarStyle(bo);
        // The style sets the native band height and the traffic-light geometry.
        handler._titleBarController?.Update();
    }

    public static void MapTitlebarTransparent(WindowHandler handler, IWindow window)
    {
        if (handler.PlatformView == null || window is not BindableObject bo)
            return;

        // An opaque titlebar takes every hit in its band, so an inline TitleBar needs it transparent.
        handler.PlatformView.TitlebarAppearsTransparent = handler.IsTitleBarInline || MacOSWindow.GetTitlebarTransparent(bo);
    }

    public static void MapTitleVisibility(WindowHandler handler, IWindow window)
    {
        if (handler.PlatformView == null || window is not BindableObject bo)
            return;

        handler.PlatformView.TitleVisibility = handler.IsTitleBarInline
            ? NSWindowTitleVisibility.Hidden
            : (NSWindowTitleVisibility)(int)MacOSWindow.GetTitleVisibility(bo);
    }

    public static void MapFullSizeContentView(WindowHandler handler, IWindow window)
    {
        if (handler.PlatformView == null || window is not BindableObject bo)
            return;

        var nsWindow = handler.PlatformView;
        bool fullSize = handler.IsTitleBarInline || MacOSWindow.GetFullSizeContentView(bo);

        if (fullSize)
            nsWindow.StyleMask |= NSWindowStyle.FullSizeContentView;
        else
            nsWindow.StyleMask &= ~NSWindowStyle.FullSizeContentView;
    }

    public static void MapTitlebarSeparatorStyle(WindowHandler handler, IWindow window)
    {
        if (handler.PlatformView == null || window is not BindableObject bo)
            return;

        // A separator would cut through a tall inline TitleBar, unless the app asked for one.
        var style = handler.IsTitleBarInline && !bo.IsSet(MacOSWindow.TitlebarSeparatorStyleProperty)
            ? MacOSTitlebarSeparatorStyle.None
            : MacOSWindow.GetTitlebarSeparatorStyle(bo);
        handler.PlatformView.TitlebarSeparatorStyle = (NSTitlebarSeparatorStyle)(int)style;
    }

    public static void MapMinMaxSize(WindowHandler handler, IWindow window)
    {
        if (handler.PlatformView == null)
            return;

        var minW = window.MinimumWidth > 0 ? (nfloat)window.MinimumWidth : 0;
        var minH = window.MinimumHeight > 0 ? (nfloat)window.MinimumHeight : 0;
        handler.PlatformView.MinSize = new CGSize(minW, minH);

        var maxW = window.MaximumWidth > 0 && window.MaximumWidth < double.MaxValue ? (nfloat)window.MaximumWidth : nfloat.MaxValue;
        var maxH = window.MaximumHeight > 0 && window.MaximumHeight < double.MaxValue ? (nfloat)window.MaximumHeight : nfloat.MaxValue;
        handler.PlatformView.MaxSize = new CGSize(maxW, maxH);
    }

#if !NET11_0_OR_GREATER
    Window? _subscribedWindow;

    void SubscribeModalEvents(IWindow window)
    {
        UnsubscribeModalEvents();

        if (window is Window w)
        {
            _subscribedWindow = w;
            w.ModalPushed += OnModalPushed;
            w.ModalPopped += OnModalPopped;
        }
    }

    void UnsubscribeModalEvents()
    {
        if (_subscribedWindow != null)
        {
            _subscribedWindow.ModalPushed -= OnModalPushed;
            _subscribedWindow.ModalPopped -= OnModalPopped;
            _subscribedWindow = null;
        }
    }

    void OnModalPushed(object? sender, ModalPushedEventArgs e)
    {
        if (_modalManager != null && MauiContext != null)
            _modalManager.PushModal(e.Modal, MauiContext, true);
    }

    void OnModalPopped(object? sender, ModalPoppedEventArgs e)
    {
        if (_modalManager != null)
            _modalManager.PopModal(true);
    }
#else
    void SubscribeModalEvents(IWindow window)
    {
    }

    void UnsubscribeModalEvents()
    {
    }
#endif
}
