namespace Microsoft.Maui.Platforms.Windows.UWP.BlazorWebView;

internal static class UWPBlazorHostPage
{
    const string BridgeScript = """
        <script>
        (function () {
          var nativeNotify = window.external.notify.bind(window.external);
          var callbacks = window.__receiveMessageCallbacks = window.__receiveMessageCallbacks || [];
          window.__dispatchMessageCallback = function (message) {
            callbacks.forEach(function (callback) {
              try { callback(message); } catch (error) { console.error(error); }
            });
          };
          window.external.sendMessage = nativeNotify;
          window.external.receiveMessage = function (callback) { callbacks.push(callback); };
          document.addEventListener("DOMContentLoaded", function () {
            if (window.Blazor && typeof window.Blazor.start === "function") {
              window.Blazor.start().catch(function (error) { console.error(error); });
            }
          });
        })();
        </script>
        """;

    internal static string InjectBridge(string html)
    {
        if (html.Contains("window.__dispatchMessageCallback", StringComparison.Ordinal))
            return html;

        var headStart = html.IndexOf("<head", StringComparison.OrdinalIgnoreCase);
        if (headStart >= 0)
        {
            var headEnd = html.IndexOf('>', headStart);
            if (headEnd >= 0)
                return html.Insert(headEnd + 1, BridgeScript);
        }

        return BridgeScript + html;
    }
}
