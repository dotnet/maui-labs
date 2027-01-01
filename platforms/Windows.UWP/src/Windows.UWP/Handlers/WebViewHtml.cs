using System.Text.Encodings.Web;

namespace Microsoft.Maui.Platforms.Windows.UWP.Handlers;

internal static class WebViewHtml
{
    public static string ApplyBaseUri(string? html, string? baseUri)
    {
        html ??= string.Empty;
        if (string.IsNullOrWhiteSpace(baseUri))
            return html;

        if (!Uri.TryCreate(baseUri, UriKind.Absolute, out _))
            throw new NotSupportedException("UWP WebView requires an absolute HTML base URI.");

        var baseElement = $"<base href=\"{HtmlEncoder.Default.Encode(baseUri)}\">";
        var headStart = html.IndexOf("<head", StringComparison.OrdinalIgnoreCase);
        if (headStart >= 0)
        {
            var headEnd = html.IndexOf('>', headStart);
            if (headEnd >= 0)
                return html.Insert(headEnd + 1, baseElement);
        }

        return $"<head>{baseElement}</head>{html}";
    }
}
