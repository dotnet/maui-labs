#if WINDOWS
using System.Text.Json;
using Microsoft.AspNetCore.Components.WebView.Maui;
using Microsoft.Maui.Handlers;
using Microsoft.Web.WebView2.Core;
using WinUIWebView = Microsoft.UI.Xaml.Controls.WebView2;

namespace Microsoft.Maui.DevFlow.Blazor;

/// <summary>
/// Windows implementation of the Blazor WebView debug service.
/// Uses WebView2's CoreWebView2.ExecuteScriptAsync for JavaScript evaluation.
/// All WebView2 API calls are marshalled to the UI thread.
/// </summary>
public class BlazorWebViewDebugService : BlazorWebViewDebugServiceBase
{
    private readonly Dictionary<CoreWebView2, int> _webViewIndexes =
        new(ReferenceEqualityComparer.Instance);

    public BlazorWebViewDebugService() { }

    /// <summary>
    /// Decodes the JSON-encoded result from WebView2's ExecuteScriptAsync.
    /// </summary>
    private static string? DecodeWebView2Result(string? result)
    {
        if (string.IsNullOrEmpty(result) || result == "null")
            return null;

        try
        {
            using var doc = JsonDocument.Parse(result);
            return doc.RootElement.ValueKind switch
            {
                JsonValueKind.String => doc.RootElement.GetString(),
                JsonValueKind.Null or JsonValueKind.Undefined => null,
                _ => doc.RootElement.GetRawText()
            };
        }
        catch
        {
            return result;
        }
    }

    public override void ConfigureHandler()
    {
        Log("[BlazorDevFlow] ConfigureHandler called (Windows)");

        BlazorWebViewHandler.BlazorWebViewMapper.AppendToMapping("ChobitsuDebug", async (handler, view) =>
        {
            Log("[BlazorDevFlow] ChobitsuDebug mapper callback triggered (Windows)");

            if (handler.PlatformView is WinUIWebView webView2)
            {
                var automationId = (handler.VirtualView as VisualElement)?.AutomationId;

                async Task CaptureWebView(CoreWebView2 coreWebView)
                {
                    if (_webViewIndexes.ContainsKey(coreWebView))
                        return;

                    var visualElement = handler.VirtualView as VisualElement;
                    EventHandler<HandlerChangingEventArgs>? handlerChanging = null;
                    global::Windows.Foundation.TypedEventHandler<CoreWebView2, CoreWebView2NavigationStartingEventArgs>? navigationStarting = null;
                    global::Windows.Foundation.TypedEventHandler<CoreWebView2, CoreWebView2NavigationCompletedEventArgs>? navigationCompleted = null;
                    ulong navigationId = 0;
                    void CleanupBridge()
                    {
                        PostToMainThread(() =>
                        {
                            coreWebView.NavigationStarting -= navigationStarting;
                            coreWebView.NavigationCompleted -= navigationCompleted;
                            if (visualElement is not null && handlerChanging is not null)
                                visualElement.HandlerChanging -= handlerChanging;
                            _webViewIndexes.Remove(coreWebView);
                        });
                    }

                    var idx = AddWebViewBridge(
                        async (script) =>
                        {
                            var result = await MainThread.InvokeOnMainThreadAsync(async () =>
                            {
                                return await coreWebView.ExecuteScriptAsync(script);
                            });
                            return DecodeWebView2Result(result);
                        },
                        () => MainThread.BeginInvokeOnMainThread(() => coreWebView.Reload()),
                        (url) => MainThread.BeginInvokeOnMainThread(() => coreWebView.Navigate(url)),
                        automationId,
                        CleanupBridge);
                    _webViewIndexes.Add(coreWebView, idx);
                    navigationStarting = (_, args) =>
                    {
                        navigationId = args.NavigationId;
                        BeginBridgeNavigation(idx);
                    };
                    navigationCompleted = async (_, args) =>
                    {
                        if (args.NavigationId != navigationId)
                            return;
                        try
                        {
                            await CompleteBridgeNavigationAsync(idx);
                        }
                        catch (Exception ex)
                        {
                            LogError($"[BlazorDevFlow] Failed to reinitialize WebView2 bridge {idx}", ex);
                        }
                    };
                    coreWebView.NavigationStarting += navigationStarting;
                    coreWebView.NavigationCompleted += navigationCompleted;
                    if (visualElement is not null)
                    {
                        handlerChanging = (_, args) =>
                        {
                            if (ReferenceEquals(args.OldHandler, handler))
                                DeactivateWebViewBridge(idx);
                        };
                        visualElement.HandlerChanging += handlerChanging;
                    }
                    Log($"[BlazorDevFlow] WebView2 captured as bridge {idx} (automationId={automationId})");
                    await InitializeBridgeAsync(idx);
                }

                if (webView2.CoreWebView2 != null)
                {
                    await CaptureWebView(webView2.CoreWebView2);
                }
                else
                {
                    async void CoreInitialized(WinUIWebView sender, Microsoft.UI.Xaml.Controls.CoreWebView2InitializedEventArgs e)
                    {
                        webView2.CoreWebView2Initialized -= CoreInitialized;
                        if (e.Exception != null)
                        {
                            Log($"[BlazorDevFlow] CoreWebView2 initialization failed: {e.Exception.Message}");
                            return;
                        }

                        await CaptureWebView(webView2.CoreWebView2!);
                    }
                    webView2.CoreWebView2Initialized += CoreInitialized;
                }
            }
            else
            {
                Log($"[BlazorDevFlow] PlatformView is not WebView2: {handler.PlatformView?.GetType().Name ?? "null"}");
            }
        });
    }
}
#endif
