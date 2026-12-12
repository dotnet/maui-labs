using System.ComponentModel;
using Microsoft.Maui.DevFlow.Driver;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using ModelContextProtocol.Protocol;

namespace Microsoft.Maui.Cli.DevFlow.Mcp.Tools;

[McpServerToolType]
public sealed class WebViewTools
{
    [McpServerTool(Name = "maui_webview_navigate"), Description("Navigate a Blazor WebView to a URL. Use this for high-level WebView navigation instead of low-level CDP commands.")]
    public static Task<string> WebViewNavigate(
        McpAgentSession session,
        [Description("URL to navigate the WebView to (e.g., '/counter', 'https://example.com')")] string url,
        [Description("WebView ID from maui_cdp_webviews (optional if only one WebView)")] string? contextId = null,
        [Description("Agent HTTP port (optional if only one agent connected)")] int? agentPort = null)
        => RunAsync(session, agentPort, async agent =>
        {
            await agent.NavigateWebViewAsync(url, contextId);
            return $"WebView navigated to '{url}'.";
        });

    [McpServerTool(Name = "maui_webview_click"), Description("Click an element in a Blazor WebView by CSS selector. Scrolls the element into view, focuses it, and clicks it.")]
    public static Task<string> WebViewClick(
        McpAgentSession session,
        [Description("CSS selector of the element to click (e.g., 'button', '#submit-btn', '.nav-link')")] string selector,
        [Description("WebView ID from maui_cdp_webviews (optional if only one WebView)")] string? contextId = null,
        [Description("Agent HTTP port (optional if only one agent connected)")] int? agentPort = null)
        => RunAsync(session, agentPort, async agent =>
        {
            await agent.ClickWebViewAsync(selector, contextId);
            return $"Clicked WebView element '{selector}'.";
        });

    [McpServerTool(Name = "maui_webview_fill"), Description("Fill text into an input element in a Blazor WebView by CSS selector. Replaces the existing value and dispatches input/change events.")]
    public static Task<string> WebViewFill(
        McpAgentSession session,
        [Description("CSS selector of the input element to fill (e.g., 'input#email', 'textarea.comment')")] string selector,
        [Description("Text to fill into the element")] string text,
        [Description("WebView ID from maui_cdp_webviews (optional if only one WebView)")] string? contextId = null,
        [Description("Agent HTTP port (optional if only one agent connected)")] int? agentPort = null)
        => RunAsync(session, agentPort, async agent =>
        {
            await agent.FillWebViewAsync(selector, text, contextId);
            return $"Filled WebView element '{selector}'.";
        });

    [McpServerTool(Name = "maui_webview_type"), Description("Type text into the currently focused element in a Blazor WebView. Use maui_webview_click to focus an element first.")]
    public static Task<string> WebViewType(
        McpAgentSession session,
        [Description("Text to type into the focused element")] string text,
        [Description("WebView ID from maui_cdp_webviews (optional if only one WebView)")] string? contextId = null,
        [Description("Agent HTTP port (optional if only one agent connected)")] int? agentPort = null)
        => RunAsync(session, agentPort, async agent =>
        {
            await agent.InsertWebViewTextAsync(text, contextId);
            return "Text typed into WebView.";
        });

    [McpServerTool(Name = "maui_webview_dom_query"), Description("Query the HTML DOM inside a Blazor WebView by CSS selector (not the native MAUI visual tree). Returns matching elements with their index, tag name, id, class, and text.")]
    public static Task<string> WebViewDomQuery(
        McpAgentSession session,
        [Description("CSS selector to query (e.g., 'button', '.nav-link', '#main-content h1')")] string selector,
        [Description("WebView ID from maui_cdp_webviews (optional if only one WebView)")] string? contextId = null,
        [Description("Agent HTTP port (optional if only one agent connected)")] int? agentPort = null)
        => RunAsync(session, agentPort, agent => agent.QueryWebViewDomAsync(selector, contextId));

    [McpServerTool(Name = "maui_webview_screenshot"), Description("Capture a screenshot of only the Blazor WebView content (not the native MAUI UI). Returns the image directly.")]
    public static Task<ContentBlock[]> WebViewScreenshot(
        McpAgentSession session,
        [Description("WebView ID from maui_cdp_webviews (optional if only one WebView)")] string? contextId = null,
        [Description("Agent HTTP port (optional if only one agent connected)")] int? agentPort = null)
        => RunAsync<ContentBlock[]>(session, agentPort, async agent =>
        {
            var bytes = await agent.WebViewScreenshotAsync(contextId);
            return [
                new TextContentBlock { Text = $"WebView screenshot captured ({bytes.Length} bytes)" },
                ImageContentBlock.FromBytes(bytes, "image/png")
            ];
        });

    static async Task<T> RunAsync<T>(McpAgentSession session, int? agentPort, Func<AgentClient, Task<T>> action)
    {
        using var agent = await session.GetAgentClientAsync(agentPort);
        try
        {
            return await action(agent);
        }
        // Lease and not-supported errors are left for McpServerHost's filter, which adds guidance.
        catch (Exception ex) when (ex is (HttpRequestException or InvalidOperationException or System.Text.Json.JsonException)
            and not (MutationLeaseException or NotSupportedByAgentException))
        {
            throw new McpException(ex.Message);
        }
    }
}
