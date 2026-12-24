using Foundation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.LifecycleEvents;
using Microsoft.Maui.Platforms.MacOS.Handlers;
using AppKit;
using ObjCRuntime;

namespace Microsoft.Maui.Platforms.MacOS.Platform;

[Register("MacOSMauiApplication")]
public abstract class MacOSMauiApplication : NSApplicationDelegate, IPlatformApplication
{
    IApplication _mauiApp = null!;
    readonly List<IWindow> _windows = new();
    readonly Queue<(NSApplication Application, NSUrl[] Urls)> _pendingUrls = new();
    MacOSMauiContext? _applicationContext;
    bool _readyForUrls;

    public IServiceProvider Services { get; protected set; } = null!;

    public IApplication Application => _mauiApp;

    /// <summary>
    /// All currently tracked MAUI windows.
    /// </summary>
    public IReadOnlyList<IWindow> Windows => _windows;

    /// <summary>
    /// The application-scoped MAUI context, used to create window scopes.
    /// </summary>
    internal MacOSMauiContext? ApplicationContext => _applicationContext;

    internal bool IsTerminating { get; private set; }

    protected abstract MauiApp CreateMauiApp();

    public override void DidFinishLaunching(NSNotification notification)
    {
        try
        {
            IPlatformApplication.Current = this;

            var mauiApp = CreateMauiApp();

            var rootContext = new MacOSMauiContext(mauiApp.Services);
            var applicationContext = rootContext.MakeApplicationScope(this);
            _applicationContext = applicationContext;

            Services = applicationContext.Services;

            _mauiApp = Services.GetRequiredService<IApplication>();

            // Set up the default macOS menu bar (App, Edit, Window) before window creation
            var menuBarOptions = Services.GetService<MacOSMenuBarOptions>();
            MenuBarManager.SetupDefaultMenuBar(menuBarOptions);

            // Wire up ApplicationHandler
            var appHandler = new ApplicationHandler();
            appHandler.SetMauiContext(applicationContext);
            appHandler.SetVirtualView(_mauiApp);

            // Create the window
            CreatePlatformWindow(applicationContext);

            FireLifecycleEvents<MacOSLifecycle.DidFinishLaunching>(del => del(notification));

            OnStarted();

            _readyForUrls = true;
            while (_pendingUrls.TryDequeue(out var pending))
                DispatchOpenUrls(pending.Application, pending.Urls);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"MAUI STARTUP EXCEPTION: {ex}");
            throw;
        }
    }

    public override void OpenUrls(NSApplication application, NSUrl[] urls)
    {
        var files = urls.Where(url => url.IsFileUrl).Select(url => url.Path).OfType<string>().ToArray();
        if (files.Length > 0)
        {
            if (RespondsToSelector(new Selector("application:openFiles:")))
                OpenFiles(application, files);
            else if (RespondsToSelector(new Selector("application:openFile:")))
            {
                foreach (var file in files)
                    OpenFile(application, file);
            }
        }

        var links = urls.Where(url => !url.IsFileUrl).ToArray();
        if (links.Length == 0)
            return;

        if (!_readyForUrls)
            _pendingUrls.Enqueue((application, links));
        else
            DispatchOpenUrls(application, links);
    }

    void DispatchOpenUrls(NSApplication application, NSUrl[] urls)
    {
        FireLifecycleEvents<MacOSLifecycle.OpenUrls>(del => del(application, urls));
    }

    [Export("applicationDidBecomeActive:")]
    public void ApplicationDidBecomeActive(NSNotification notification)
    {
        foreach (var w in _windows.ToArray()) w.Activated();
        FireLifecycleEvents<MacOSLifecycle.DidBecomeActive>(del => del(notification));
    }

    [Export("applicationDidResignActive:")]
    public void ApplicationDidResignActive(NSNotification notification)
    {
        foreach (var w in _windows.ToArray()) w.Deactivated();
        FireLifecycleEvents<MacOSLifecycle.DidResignActive>(del => del(notification));
    }

    [Export("applicationDidHide:")]
    public void ApplicationDidHide(NSNotification notification)
    {
        foreach (var w in _windows.ToArray()) w.Stopped();
        FireLifecycleEvents<MacOSLifecycle.DidHide>(del => del(notification));
    }

    [Export("applicationDidUnhide:")]
    public void ApplicationDidUnhide(NSNotification notification)
    {
        foreach (var w in _windows.ToArray()) w.Resumed();
        FireLifecycleEvents<MacOSLifecycle.DidUnhide>(del => del(notification));
    }

    /// <summary>
    /// Clicking the Dock icon (or opening the app again from Finder) while it has no visible window.
    /// A minimized or hidden window is restored; when every window has been closed a new one is created through
    /// <see cref="IApplication.CreateWindow"/>, as Mac Catalyst does with a new scene.
    /// </summary>
    public override bool ApplicationShouldHandleReopen(NSApplication sender, bool hasVisibleWindows)
    {
        if (IsTerminating)
            return false;

        if (hasVisibleWindows)
            return true;

        var windows = _windows
            .Select(w => w.Handler?.PlatformView as NSWindow)
            .OfType<NSWindow>()
            .ToArray();
        var window = windows.FirstOrDefault(w => w.IsMiniaturized) ?? windows.FirstOrDefault();

        if (window != null)
            BringToFront(window);
        else if (_windows.Count == 0 && _applicationContext != null)
            CreatePlatformWindow(_applicationContext);

        // handled here - AppKit's default would only deminiaturize, and does nothing without a window
        return false;
    }

    [Export("applicationWillTerminate:")]
    public void ApplicationWillTerminate(NSNotification notification)
    {
        IsTerminating = true;
        foreach (var w in _windows.ToArray())
        {
            // Remove before notifying user code, which may close other windows re-entrantly.
            if (_windows.Remove(w))
            {
                if (w.Handler is WindowHandler handler)
                    handler.OnWindowClosed(null);
                else
                    w.Destroying();
            }
        }
        FireLifecycleEvents<MacOSLifecycle.WillTerminate>(del => del(notification));
    }

    /// <summary>
    /// Called after the MAUI application and window have been fully initialized.
    /// Override to perform post-startup actions like starting debug agents.
    /// </summary>
    protected virtual void OnStarted() { }

    private void CreatePlatformWindow(MacOSMauiContext applicationContext)
    {
        CreatePlatformWindow(applicationContext, null);
    }

    internal void CreatePlatformWindow(MacOSMauiContext applicationContext, Microsoft.Maui.Handlers.OpenWindowRequest? request)
    {
        var activationState = request?.State is IPersistedState state
            ? new ActivationState(applicationContext, state)
            : new ActivationState(applicationContext);
        var virtualWindow = _mauiApp.CreateWindow(activationState);
        AddWindow(virtualWindow);

        var platformWindow = new NSWindow();
        var windowContext = applicationContext.MakeWindowScope(platformWindow);

        var windowHandler = new WindowHandler();
        windowHandler.SetMauiContext(windowContext);
        windowHandler.SetVirtualView(virtualWindow);

        virtualWindow.Created();
        windowHandler.StartReportingFrame();
        virtualWindow.Activated();
    }

    /// <summary>
    /// Restores <paramref name="window"/> if it is minimized and makes it the key window of the active app.
    /// </summary>
    internal static void BringToFront(NSWindow window)
    {
        if (window.IsMiniaturized)
            window.Deminiaturize(null);

        // Activate() is only a request under macOS 14's cooperative activation and is ignored while the app is
        // in the background - e.g. "Show window" from a status-bar item - leaving the window on screen but not key.
        // The deprecated call still brings the app forward.
#pragma warning disable CA1422
        NSApplication.SharedApplication.ActivateIgnoringOtherApps(true);
#pragma warning restore CA1422
        window.MakeKeyAndOrderFront(null);
    }

    internal void AddWindow(IWindow window) => _windows.Add(window);

    internal void RemoveWindow(IWindow window) => _windows.Remove(window);

    void FireLifecycleEvents<TDelegate>(Action<TDelegate> action) where TDelegate : Delegate
    {
        var lifecycleService = Services?.GetService<ILifecycleEventService>();
        if (lifecycleService == null)
            return;

        lifecycleService.InvokeEvents(typeof(TDelegate).Name, action);
    }
}
