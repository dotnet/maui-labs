using System.Collections.Specialized;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.WebView;
using Microsoft.AspNetCore.Components.WebView.Maui;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Maui.Handlers;
using Microsoft.Maui.Platforms.Shared;
using Microsoft.Maui.Platforms.Windows.UWP.Handlers;
using Microsoft.Web.WebView2.Core;
using NativeWebView = Microsoft.UI.Xaml.Controls.WebView2;

namespace Microsoft.Maui.Platforms.Windows.UWP.BlazorWebView;

public sealed class BlazorWebViewHandler : UWPViewHandler<IBlazorWebView, NativeWebView>
#if !NET10_0
    , IBlazorWebViewHandler
#endif
{
    public static readonly IPropertyMapper<IBlazorWebView, BlazorWebViewHandler> Mapper =
        new PropertyMapper<IBlazorWebView, BlazorWebViewHandler>(ViewHandler.ViewMapper)
        {
            [nameof(IBlazorWebView.HostPage)] = MapHostPage,
            [nameof(IBlazorWebView.RootComponents)] = MapRootComponents,
            [nameof(IBlazorWebView.StartPath)] = MapStartPath,
        };

    RootComponentReconciler<RootComponent> _rootComponentReconciler = new();
    IBlazorWebView? _virtualView;
    RootComponentsCollection? _observedRootComponents;
    UWPWebViewManager? _webViewManager;
    bool _initialized;

    public BlazorWebViewHandler() : base(Mapper, ViewHandler.ViewCommandMapper)
    {
    }

    public override void SetVirtualView(IView view)
    {
        _virtualView = (IBlazorWebView)view;
        base.SetVirtualView(view);
    }

    protected override NativeWebView CreatePlatformView()
    {
        _virtualView?.BlazorWebViewInitializing(new BlazorWebViewInitializingEventArgs());
        var view = new NativeWebView();
        view.Resources.MergedDictionaries.Add(new Microsoft.UI.Xaml.Controls.XamlControlsResources());
        return view;
    }

    protected override void ConnectHandler(NativeWebView platformView)
    {
        platformView.Loaded += OnLoaded;
        platformView.NavigationStarting += OnNavigationStarting;
        base.ConnectHandler(platformView);
        if (platformView.IsLoaded)
            OnLoaded(platformView, null!);
    }

    async void OnLoaded(object sender, global::Windows.UI.Xaml.RoutedEventArgs args)
    {
        var view = (NativeWebView)sender;
        view.Loaded -= OnLoaded;
        try
        {
            await view.EnsureCoreWebView2Async();
            await view.Dispatcher.RunAsync(global::Windows.UI.Core.CoreDispatcherPriority.Normal, () =>
            {
                if (!ReferenceEquals(PlatformView, view) || _virtualView is null)
                    return;
                view.CoreWebView2.WebMessageReceived += OnWebMessageReceived;
                view.CoreWebView2.NewWindowRequested += OnNewWindowRequested;
                _initialized = true;
#if NET10_0
                _virtualView.BlazorWebViewInitialized(new BlazorWebViewInitializedEventArgs());
#else
                _virtualView.BlazorWebViewInitialized(new BlazorWebViewInitializedEventArgs(view));
#endif
                StartWebView();
            });
        }
        catch (Exception exception)
        {
            MauiContext?.Services.GetService<ILogger<BlazorWebViewHandler>>()?
                .LogError(exception, "UWP Blazor WebView2 initialization failed.");
        }
    }

    protected override void DisconnectHandler(NativeWebView platformView)
    {
        platformView.Loaded -= OnLoaded;
        platformView.NavigationStarting -= OnNavigationStarting;
        if (_initialized)
        {
            platformView.CoreWebView2.WebMessageReceived -= OnWebMessageReceived;
            platformView.CoreWebView2.NewWindowRequested -= OnNewWindowRequested;
        }
        _initialized = false;
        ObserveRootComponents(null);
        var manager = _webViewManager;
        _webViewManager = null;
        _virtualView = null;
        if (manager is not null)
        {
            manager.Detach();
            _ = DisposeManagerAsync(manager);
        }
        base.DisconnectHandler(platformView);
    }

    public IFileProvider CreateFileProvider(string contentRootDir)
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, contentRootDir));
        if (!Directory.Exists(root))
            throw new DirectoryNotFoundException($"Blazor content root was not found: '{root}'.");
        return new PhysicalFileProvider(root);
    }

#if !NET10_0
    public Task<bool> TryDispatchAsync(Action<IServiceProvider> workItem)
    {
        ArgumentNullException.ThrowIfNull(workItem);
        return _webViewManager?.TryDispatchAsync(workItem) ?? Task.FromResult(false);
    }
#endif

    static void MapHostPage(BlazorWebViewHandler handler, IBlazorWebView webView)
        => handler.StartWebView();

    static void MapRootComponents(BlazorWebViewHandler handler, IBlazorWebView webView)
    {
        handler.ObserveRootComponents(webView.RootComponents);
        handler.StartWebView();
    }

    static void MapStartPath(BlazorWebViewHandler handler, IBlazorWebView webView)
    {
        if (handler._webViewManager is { } manager)
            manager.Navigate(webView.StartPath);
        else
            handler.StartWebView();
    }

    void StartWebView()
    {
        if (!_initialized || _webViewManager is not null || _virtualView?.HostPage is not { Length: > 0 } hostPage)
            return;

        var normalizedHostPage = hostPage.Replace('\\', Path.DirectorySeparatorChar);
        var contentRoot = Path.GetDirectoryName(normalizedHostPage) ?? string.Empty;
        var hostPageRelativePath = Path.GetFileName(normalizedHostPage);
        var appBaseUri = new Uri("https://app.maui.local/");
        _rootComponentReconciler = new();
        _webViewManager = new UWPWebViewManager(
            PlatformView,
            MauiContext!.Services,
            new UWPBlazorDispatcher(PlatformView.Dispatcher),
            appBaseUri,
            CreateFileProvider(contentRoot),
            _virtualView.JSComponents,
            hostPageRelativePath);

        SynchronizeRootComponents();
        _webViewManager.Navigate(_virtualView.StartPath);
    }

    void ObserveRootComponents(RootComponentsCollection? components)
    {
        if (ReferenceEquals(_observedRootComponents, components))
            return;

        if (_observedRootComponents is not null)
            _observedRootComponents.CollectionChanged -= OnRootComponentsChanged;
        _observedRootComponents = components;
        if (_observedRootComponents is not null)
            _observedRootComponents.CollectionChanged += OnRootComponentsChanged;
        SynchronizeRootComponents();
    }

    void OnRootComponentsChanged(object? sender, NotifyCollectionChangedEventArgs args)
        => SynchronizeRootComponents();

    void SynchronizeRootComponents()
    {
        var manager = _webViewManager;
        var components = _observedRootComponents;
        if (manager is null || components is null)
            return;

        _ = SynchronizeRootComponentsAsync(manager, components, _rootComponentReconciler);
    }

    async Task SynchronizeRootComponentsAsync(
        UWPWebViewManager manager,
        RootComponentsCollection components,
        RootComponentReconciler<RootComponent> reconciler)
    {
        try
        {
            await manager.Dispatcher.InvokeAsync(() => reconciler.SynchronizeAsync(
                () => ReferenceEquals(_webViewManager, manager) && ReferenceEquals(_observedRootComponents, components)
                    ? components.ToArray()
                    : [],
                component => manager.AddRootComponentAsync(
                    component.ComponentType
                        ?? throw new InvalidOperationException("A Blazor root component must specify a component type."),
                    component.Selector
                        ?? throw new InvalidOperationException("A Blazor root component must specify a selector."),
                    ParameterView.FromDictionary(component.Parameters ?? new Dictionary<string, object?>())),
                component => manager.RemoveRootComponentAsync(
                    component.Selector
                        ?? throw new InvalidOperationException("A Blazor root component must specify a selector."))));
        }
        catch (Exception exception)
        {
            MauiContext?.Services.GetService<ILogger<BlazorWebViewHandler>>()?
                .LogError(exception, "UWP Blazor root component synchronization failed.");
        }
    }

    void OnWebMessageReceived(CoreWebView2 sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        if (_webViewManager is not { } manager
            || !Uri.TryCreate(args.Source, UriKind.Absolute, out var sourceUri)
            || UWPBlazorNavigationPolicy.IsExternal(sourceUri, manager.AppBaseUri))
            return;

        manager.ReceiveMessage(sourceUri, args.TryGetWebMessageAsString());
    }

    void OnNavigationStarting(NativeWebView sender, CoreWebView2NavigationStartingEventArgs args)
    {
        if (_webViewManager is not { } manager
            || !Uri.TryCreate(args.Uri, UriKind.Absolute, out var uri)
            || !UWPBlazorNavigationPolicy.IsExternal(uri, manager.AppBaseUri))
            return;

        args.Cancel = true;
        _ = LaunchUriAsync(uri);
    }

    void OnNewWindowRequested(CoreWebView2 sender, CoreWebView2NewWindowRequestedEventArgs args)
    {
        if (!Uri.TryCreate(args.Uri, UriKind.Absolute, out var uri))
            return;

        args.Handled = true;
        _ = LaunchUriAsync(uri);
    }

    async Task LaunchUriAsync(Uri uri)
    {
        try
        {
            if (!await global::Windows.System.Launcher.LaunchUriAsync(uri))
            {
                MauiContext?.Services.GetService<ILogger<BlazorWebViewHandler>>()?
                    .LogWarning("The system could not open the external Blazor WebView link {Uri}.", uri);
            }
        }
        catch (Exception exception)
        {
            MauiContext?.Services.GetService<ILogger<BlazorWebViewHandler>>()?
                .LogError(exception, "Opening external Blazor WebView link {Uri} failed.", uri);
        }
    }

    async Task DisposeManagerAsync(UWPWebViewManager manager)
    {
        try
        {
            await manager.DisposeAsync();
        }
        catch (Exception exception)
        {
            MauiContext?.Services.GetService<ILogger<BlazorWebViewHandler>>()?
                .LogError(exception, "UWP Blazor WebView disposal failed.");
        }
    }
}
