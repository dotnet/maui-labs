using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Microsoft.Maui.Platforms.Windows.UWP.Analyzers.Tests;

public class XboxCompatibilityAnalyzerTests
{
    // Stand-ins for the MAUI APIs, so the tests do not need a MAUI reference.
    const string Stubs = """
        namespace Microsoft.Maui.ApplicationModel.DataTransfer
        {
            public interface IClipboard { void SetText(string text); }
            public static class Clipboard { public static IClipboard Default => null!; }
        }
        namespace Microsoft.Maui.Storage
        {
            public static class Preferences { public static void Set(string key, string value) { } }
        }
        namespace Microsoft.Maui.Controls
        {
            public class Window { public double Width { get; set; } public string Title { get; set; } = ""; }
            public class PointerGestureRecognizer { }
            public class WebView { }
        }
        namespace Microsoft.AspNetCore.Components.WebView.Maui { public class BlazorWebView { } }
        namespace Microsoft.Maui.Platforms.Windows.UWP.BlazorWebView { public class UWPBlazorWebView { } }
        """;

    [Theory]
    [InlineData("Microsoft.Maui.ApplicationModel.DataTransfer.Clipboard.Default.SetText(\"a\");", "MAUIXBOX001")]
    [InlineData("Microsoft.Maui.ApplicationModel.DataTransfer.IClipboard c = null!; c.SetText(\"a\");", "MAUIXBOX001")]
    [InlineData("var w = new Microsoft.Maui.Controls.Window { Width = 1 };", "MAUIXBOX008")]
    [InlineData("var p = new Microsoft.Maui.Controls.PointerGestureRecognizer();", "MAUIXBOX009")]
    [InlineData("var w = new Microsoft.Maui.Controls.WebView();", "MAUIXBOX010")]
    [InlineData("var b = new Microsoft.AspNetCore.Components.WebView.Maui.BlazorWebView();", "MAUIXBOX010")]
    [InlineData("var b = new Microsoft.Maui.Platforms.Windows.UWP.BlazorWebView.UWPBlazorWebView();", "MAUIXBOX010")]
    public async Task UnsupportedApi_ReportsOneWarning(string statement, string id)
    {
        var diagnostic = Assert.Single(await AnalyzeAsync(statement));

        Assert.Equal(id, diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Warning, diagnostic.Severity);
    }

    [Theory]
    [InlineData("Microsoft.Maui.Storage.Preferences.Set(\"a\", \"b\");")]
    [InlineData("var w = new Microsoft.Maui.Controls.Window { Title = \"a\" };")]
    [InlineData("var n = nameof(Microsoft.Maui.ApplicationModel.DataTransfer.Clipboard.Default);")]
    public async Task SupportedUsage_ReportsNothing(string statement) =>
        Assert.Empty(await AnalyzeAsync(statement));

    static async Task<ImmutableArray<Diagnostic>> AnalyzeAsync(string statement)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create(
            "Test",
            [
                CSharpSyntaxTree.ParseText("#nullable enable\n" + Stubs),
                CSharpSyntaxTree.ParseText($"#nullable enable\nclass C {{ void M() {{ {statement} }} }}"),
            ],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        return await compilation
            .WithAnalyzers([new XboxCompatibilityAnalyzer()])
            .GetAnalyzerDiagnosticsAsync();
    }
}
