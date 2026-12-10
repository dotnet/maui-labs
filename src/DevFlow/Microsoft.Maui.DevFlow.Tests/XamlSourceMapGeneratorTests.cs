using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Maui.DevFlow.Agent.Core.SourceMapping;
using Microsoft.Maui.DevFlow.Analyzers;

namespace Microsoft.Maui.DevFlow.Tests;

/// <summary>
/// Verifies the <see cref="XamlSourceMapGenerator"/> emits a correct per-assembly provider +
/// module initializer, and that the generated code — when compiled, loaded, and its module
/// initializer run — registers a map with <see cref="XamlSourceMapRegistry"/> that matches the
/// runtime parser. This is the end-to-end proof that click-to-XAML maps are real (not null).
/// </summary>
[Collection("XamlSourceMapRegistry")]
public class XamlSourceMapGeneratorTests
{
    private const string SampleXaml =
        "<ContentPage xmlns=\"http://schemas.microsoft.com/dotnet/2021/maui\"\n" +
        "             xmlns:x=\"http://schemas.microsoft.com/winfx/2009/xaml\"\n" +
        "             x:Class=\"TestApp.MainPage\">\n" +
        "    <VerticalStackLayout>\n" +
        "        <Label Text=\"Hello\" />\n" +
        "        <Button Text=\"Click\" />\n" +
        "    </VerticalStackLayout>\n" +
        "</ContentPage>\n";

    private const string GloballyDeclaredNamespacesXaml =
        "<ContentPage x:Class=\"TestApp.MainPage\">\n" +
        "    <VerticalStackLayout>\n" +
        "        <Label Text=\"Hello\" />\n" +
        "        <Button Text=\"Click\" />\n" +
        "    </VerticalStackLayout>\n" +
        "</ContentPage>\n";

    private const string ProjectNamespacePrefixSource =
        "[assembly: Microsoft.Maui.Controls.XmlnsPrefixAttribute("
        + "\"http://schemas.test/widgets\", \"widgets\")]\n"
        + "[assembly: Microsoft.Maui.Controls.XmlnsDefinitionAttribute("
        + "\"http://schemas.test/widgets\", \"TestControls\")]\n"
        + "[assembly: Microsoft.Maui.Controls.XmlnsPrefixAttribute("
        + "\"http://schemas.test/helpers\", \"helpers\")]\n"
        + "[assembly: Microsoft.Maui.Controls.XmlnsDefinitionAttribute("
        + "\"http://schemas.test/helpers\", \"TestHelpers\")]\n"
        + "namespace TestControls { public class CustomView { } public class SharedView { } }\n"
        + "namespace TestHelpers { public class SharedView { } }\n";

    private const string XamlWithProjectPrefix =
        "<ContentPage x:Class=\"TestApp.MainPage\">\n" +
        "    <widgets:CustomView>\n" +
        "        <Label Text=\"Hello\" />\n" +
        "    </widgets:CustomView>\n" +
        "</ContentPage>\n";

    private const string XamlWithCollidingTypeNames =
        "<ContentPage x:Class=\"TestApp.MainPage\">\n" +
        "    <widgets:SharedView />\n" +
        "    <helpers:SharedView />\n" +
        "</ContentPage>\n";

    private const string XamlWithLocalTypeAndGlobalNamespace =
        "<ContentPage x:Class=\"TestApp.MainPage\" xmlns:local=\"clr-namespace:TestControls\">\n" +
        "    <local:Button />\n" +
        "</ContentPage>\n";

    private const string GlobalNamespaceAggregationSource =
        "[assembly: Microsoft.Maui.Controls.XmlnsDefinitionAttribute("
        + "\"http://schemas.microsoft.com/dotnet/maui/global\", "
        + "\"http://schemas.microsoft.com/dotnet/2021/maui\")]\n"
        + "namespace TestControls { public class Button { } }\n";

    private const string PrefixCollisionXaml =
        "<ContentPage x:Class=\"TestApp.MainPage\">\n" +
        "    <widgets:SharedView />\n" +
        "</ContentPage>\n";

    private const string AppPrefixCollisionSource =
        "[assembly: Microsoft.Maui.Controls.XmlnsPrefixAttribute("
        + "\"http://schemas.test/app\", \"widgets\")]\n"
        + "[assembly: Microsoft.Maui.Controls.XmlnsDefinitionAttribute("
        + "\"http://schemas.test/app\", \"AppControls\")]\n"
        + "namespace AppControls { public class SharedView { } }\n";

    private const string DirectPrefixCollisionSource =
        "[assembly: Microsoft.Maui.Controls.XmlnsPrefixAttribute("
        + "\"http://schemas.test/direct\", \"widgets\")]\n"
        + "[assembly: Microsoft.Maui.Controls.XmlnsDefinitionAttribute("
        + "\"http://schemas.test/direct\", \"DirectControls\")]\n"
        + "namespace DirectControls { public class SharedView : TransitiveControls.BaseView { } }\n";

    private const string TransitivePrefixCollisionSource =
        "[assembly: Microsoft.Maui.Controls.XmlnsPrefixAttribute("
        + "\"http://schemas.test/transitive\", \"widgets\")]\n"
        + "[assembly: Microsoft.Maui.Controls.XmlnsDefinitionAttribute("
        + "\"http://schemas.test/transitive\", \"TransitiveControls\")]\n"
        + "namespace TransitiveControls { public class BaseView { } }\n";

    private const string ResourceDictionaryXaml =
        "<ResourceDictionary xmlns=\"http://schemas.microsoft.com/dotnet/2021/maui\"\n" +
        "                    xmlns:x=\"http://schemas.microsoft.com/winfx/2009/xaml\">\n" +
        "    <Color x:Key=\"Primary\">#512BD4</Color>\n" +
        "</ResourceDictionary>\n";

    [Fact]
    public void Generator_EmitsProvider_ForXamlWithClass()
    {
        var (output, diagnostics, generated) = Run(("MainPage.xaml", SampleXaml, true));

        Assert.Empty(diagnostics);
        Assert.Contains("__DevFlowXamlSourceMapProvider", generated);
        Assert.Contains("IXamlSourceMapProvider", generated);
        Assert.Contains("ModuleInitializer", generated);
        Assert.Contains("XamlSourceMapRegistry.Register", generated);
        Assert.Contains("TestApp.MainPage", generated);

        // The generated source must compile cleanly against Agent.Core.
        var errors = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.Empty(errors);
    }

    [Fact]
    public void GeneratedProvider_ReusesTypeMetadata_UntilInvalidated()
    {
        var (output, diagnostics, _) = Run(("MainPage.xaml", SampleXaml, true));
        Assert.Empty(diagnostics);
        using var ms = new System.IO.MemoryStream();
        Assert.True(output.Emit(ms).Success);
        var providerType = Assembly.Load(ms.ToArray()).GetType(
            "Microsoft.Maui.DevFlow.Agent.Core.SourceMapping.Generated.__DevFlowXamlSourceMapProvider")!;
        var provider = (IXamlSourceMapProvider)Activator.CreateInstance(providerType, nonPublic: true)!;
        var metadataField = providerType.GetField("_metadata", BindingFlags.Instance | BindingFlags.NonPublic)!;

        Assert.NotNull(provider.GetMap("TestApp.MainPage"));
        var first = metadataField.GetValue(provider);
        Assert.NotNull(first);
        Assert.NotNull(provider.GetMap("TestApp.MainPage"));
        Assert.Same(first, metadataField.GetValue(provider));

        provider.InvalidateCache();
        Assert.NotNull(provider.GetMap("TestApp.MainPage"));
        var rebuilt = metadataField.GetValue(provider);
        Assert.NotNull(rebuilt);
        Assert.NotSame(first, rebuilt);
    }

    [Fact]
    public void Generator_XamlAndTypeMappingEdits_DoNotChangeFieldInitializers()
    {
        var (originalOutput, originalDiagnostics, original) =
            Run(("MainPage.xaml", SampleXaml, true, "/project/MainPage.xaml"), ProjectNamespacePrefixSource);
        var updatedXaml = SampleXaml.Replace(
            "<Label Text=\"Hello\" />",
            "<widgets:CustomView xmlns:widgets=\"http://schemas.test/widgets\" />");
        var (updatedOutput, updatedDiagnostics, updated) =
            Run(("MainPage.xaml", updatedXaml, true, "/project/MainPage.xaml"), ProjectNamespacePrefixSource);

        Assert.Empty(originalDiagnostics);
        Assert.Empty(updatedDiagnostics);
        Assert.Empty(originalOutput.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        Assert.Empty(updatedOutput.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        Assert.NotNull(original);
        Assert.NotNull(updated);
        Assert.NotEqual(original, updated);
        Assert.Contains("TestControls.CustomView", updated);

        static string[] Fields(string source) => CSharpSyntaxTree.ParseText(source)
            .GetRoot().DescendantNodes().OfType<FieldDeclarationSyntax>()
            .Select(field => field.NormalizeWhitespace().ToFullString()).ToArray();

        Assert.Equal(Fields(original!), Fields(updated!));
    }

    [Fact]
    public void GeneratedProvider_RecordsMauiDocumentIdentityWithoutEmbeddingAbsolutePaths()
    {
        var project = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "SourceMapProject");
        var path = System.IO.Path.Combine(project, "Views", "MainPage.xaml");
        var (output, diagnostics, generated) = Run(
            ("MainPage.xaml", SampleXaml, true, path),
            relativePath: @"Linked\MainPage.xaml",
            projectDirectory: project);

        Assert.Empty(diagnostics);
        Assert.NotNull(generated);
        Assert.DoesNotContain(project, generated, StringComparison.Ordinal);
        XamlSourceMapRegistry.Instance.Reset();
        try
        {
            LoadAndRunModuleInitializer(output);
            var map = Assert.IsType<XamlSourceMap>(
                XamlSourceMapRegistry.Instance.GetMap("TestApp.MainPage"));
            Assert.Equal("Views/MainPage.xaml", map.File);
            Assert.Equal("Linked/MainPage.xaml", map.DiagnosticsPath);
            Assert.Equal(output.AssemblyName, map.DiagnosticsAssembly);
        }
        finally
        {
            XamlSourceMapRegistry.Instance.Reset();
        }
    }

    [Fact]
    public void GeneratedProvider_RegistersMap_ForXamlWithProjectWideNamespaces()
    {
        var (output, diagnostics, generated) =
            Run(("MainPage.xaml", GloballyDeclaredNamespacesXaml, true));

        Assert.Empty(diagnostics);
        Assert.NotNull(generated);
        Assert.Contains("TestApp.MainPage", generated);
        Assert.Contains("__DevFlowXamlSourceMapProvider", generated);
        Assert.Empty(output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        XamlSourceMapRegistry.Instance.Reset();
        try
        {
            LoadAndRunModuleInitializer(output);

            var map = XamlSourceMapRegistry.Instance.GetMap("TestApp.MainPage");
            Assert.NotNull(map);
            Assert.True(map!.TryGet("0/0", out var entry));
            Assert.Equal("Label", entry.TypeName);
        }
        finally
        {
            XamlSourceMapRegistry.Instance.Reset();
        }
    }

    [Fact]
    public void GeneratedProvider_UsesAssemblyXmlnsPrefix_ForProjectWideCustomNamespace()
    {
        var (output, diagnostics, generated) =
            Run(
                ("MainPage.xaml", XamlWithProjectPrefix, true, @"C:\proj\MainPage.xaml"),
                ProjectNamespacePrefixSource);

        Assert.Empty(diagnostics);
        Assert.NotNull(generated);
        Assert.Contains("widgets", generated);
        Assert.Contains("http://schemas.test/widgets", generated);
        Assert.Contains("TestControls.CustomView", generated);

        XamlSourceMapRegistry.Instance.Reset();
        try
        {
            LoadAndRunModuleInitializer(output);

            var map = Assert.IsType<XamlSourceMap>(
                XamlSourceMapRegistry.Instance.GetMap("TestApp.MainPage"));
            Assert.True(map.TryGet("0", out var customControl));
            Assert.Equal("CustomView", customControl.TypeName);
            Assert.Equal("TestControls.CustomView", customControl.FullTypeName);
            Assert.True(map.TryGet("0/0", out var label));
            Assert.Equal("Label", label.TypeName);
        }
        finally
        {
            XamlSourceMapRegistry.Instance.Reset();
        }
    }

    [Fact]
    public void GeneratedProvider_ResolvesSameNamedTypes_ByXmlNamespace()
    {
        var (output, diagnostics, generated) =
            Run(
                ("MainPage.xaml", XamlWithCollidingTypeNames, true, @"C:\proj\MainPage.xaml"),
                ProjectNamespacePrefixSource);

        Assert.Empty(diagnostics);
        Assert.NotNull(generated);
        XamlSourceMapRegistry.Instance.Reset();
        try
        {
            LoadAndRunModuleInitializer(output);

            var map = Assert.IsType<XamlSourceMap>(
                XamlSourceMapRegistry.Instance.GetMap("TestApp.MainPage"));
            Assert.True(map.TryGet("0", out var widget));
            Assert.Equal("TestControls.SharedView", widget.FullTypeName);
            Assert.True(map.TryGet("1", out var helper));
            Assert.Equal("TestHelpers.SharedView", helper.FullTypeName);
        }
        finally
        {
            XamlSourceMapRegistry.Instance.Reset();
        }
    }

    [Fact]
    public void GeneratedProvider_ResolvesLocalType_WhenAppAggregatesGlobalNamespace()
    {
        var (output, diagnostics, generated) =
            Run(
                ("MainPage.xaml", XamlWithLocalTypeAndGlobalNamespace, true, @"C:\proj\MainPage.xaml"),
                GlobalNamespaceAggregationSource);

        Assert.Empty(diagnostics);
        Assert.NotNull(generated);
        Assert.Contains("TestControls.Button", generated);
        Assert.DoesNotContain("Microsoft.Maui.Controls.Button", generated);
        Assert.Empty(output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        XamlSourceMapRegistry.Instance.Reset();
        try
        {
            LoadAndRunModuleInitializer(output);

            var map = Assert.IsType<XamlSourceMap>(
                XamlSourceMapRegistry.Instance.GetMap("TestApp.MainPage"));
            Assert.True(map.TryGet("0", out var localButton));
            Assert.Equal("TestControls.Button", localButton.FullTypeName);
        }
        finally
        {
            XamlSourceMapRegistry.Instance.Reset();
        }
    }

    [Fact]
    public void Generator_UsesXmlnsPrefix_FromReferencedAssembly()
    {
        var (_, diagnostics, generated) =
            Run(
                ("MainPage.xaml", XamlWithProjectPrefix, true, @"C:\proj\MainPage.xaml"),
                additionalReference: CreateNamespacePrefixReference());

        Assert.Empty(diagnostics);
        Assert.Contains("widgets", generated);
        Assert.Contains("http://schemas.test/widgets", generated);
        Assert.Contains("TestControls.CustomView", generated);
    }

    [Fact]
    public void Generator_PrefixCollision_UsesAppThenDirectReferences_AndIgnoresTransitive()
    {
        var transitiveReference = CreateNamespacePrefixReference(
            "TransitivePrefixReference",
            TransitivePrefixCollisionSource);
        var directReference = CreateNamespacePrefixReference(
            "DirectPrefixReference",
            DirectPrefixCollisionSource,
            transitiveReference);
        var (output, diagnostics, generated) =
            Run(
                ("MainPage.xaml", PrefixCollisionXaml, true, @"C:\proj\MainPage.xaml"),
                AppPrefixCollisionSource,
                directReference);

        Assert.Empty(diagnostics);
        Assert.NotNull(generated);
        Assert.Empty(output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        Assert.Contains("DirectControls.SharedView", generated);
        Assert.DoesNotContain("AppControls.SharedView", generated);
        Assert.DoesNotContain("TransitiveControls.SharedView", generated);
    }

    [Fact]
    public void Generator_CachesOutput_WhenUnrelatedCodeChanges()
    {
        var parseOptions = new CSharpParseOptions(LanguageVersion.Latest);
        var compilation = CSharpCompilation.Create(
            "IncrementalTest",
            references: References,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var file = new TestAdditionalText(@"C:\proj\MainPage.xaml", SampleXaml);
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new XamlSourceMapGenerator().AsSourceGenerator()],
            additionalTexts: [file],
            parseOptions: parseOptions,
            optionsProvider: new TestOptionsProvider(file, marked: true),
            driverOptions: new GeneratorDriverOptions(
                IncrementalGeneratorOutputKind.None,
                trackIncrementalGeneratorSteps: true));

        driver = driver.RunGenerators(compilation);
        compilation = compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText("class Other {}", parseOptions));
        driver = driver.RunGenerators(compilation);

        var outputSteps = driver.GetRunResult().Results.Single().TrackedOutputSteps
            .SelectMany(step => step.Value)
            .SelectMany(step => step.Outputs)
            .ToArray();
        Assert.NotEmpty(outputSteps);
        Assert.All(outputSteps, output => Assert.Equal(IncrementalStepRunReason.Cached, output.Reason));

        compilation = compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText(ProjectNamespacePrefixSource, parseOptions));
        driver = driver.RunGenerators(compilation);
        Assert.Contains("widgets", driver.GetRunResult().GeneratedTrees.Single().ToString());
    }

    [Fact]
    public void Generator_Skips_WhenDevFlowXamlMetadataMissing()
    {
        // Same file, but not marked with DevFlowXaml=true → not consumed.
        var (_, _, generated) = Run(("MainPage.xaml", SampleXaml, false));
        Assert.Null(generated);
    }

    [Fact]
    public void Generator_Skips_XamlWithoutClass()
    {
        // A ResourceDictionary has no x:Class → nothing to map to a runtime type.
        var (_, _, generated) = Run(("Colors.xaml", ResourceDictionaryXaml, true));
        Assert.Null(generated);
    }

    [Fact]
    public void GeneratedProvider_EndToEnd_RegistersMapMatchingParser()
    {
        var path = System.IO.Path.Combine("proj", "TestApp", "MainPage.xaml");
        // The generator normalizes to a project-relative path (falling back to the file name when
        // MSBuildProjectDirectory is unavailable, as here) so shipped assemblies never embed
        // developer-machine paths. The inspector resolves it against the registered project.
        const string mappedFile = "MainPage.xaml";
        var (output, diagnostics, generated) = Run(("MainPage.xaml", SampleXaml, true, path));
        Assert.Empty(diagnostics);
        Assert.NotNull(generated);

        XamlSourceMapRegistry.Instance.Reset();
        try
        {
            // Before loading the generated assembly, the type is unmapped.
            Assert.Null(XamlSourceMapRegistry.Instance.GetMap("TestApp.MainPage"));

            LoadAndRunModuleInitializer(output);

            var map = XamlSourceMapRegistry.Instance.GetMap("TestApp.MainPage");
            Assert.NotNull(map);
            Assert.Equal(mappedFile, map!.File);

            // The generated map must equal what the runtime parser produces from the same text.
            var expected = XamlSourceMap.Parse(SampleXaml, mappedFile);
            Assert.NotNull(expected);

            AssertEntry(map, "", expected!, "ContentPage");
            AssertEntry(map, "0", expected!, "VerticalStackLayout");
            AssertEntry(map, "0/0", expected!, "Label");
            AssertEntry(map, "0/1", expected!, "Button");

            // An unrelated type stays unmapped (and is not negatively cached forever).
            Assert.Null(XamlSourceMapRegistry.Instance.GetMap("TestApp.OtherPage"));
        }
        finally
        {
            XamlSourceMapRegistry.Instance.Reset();
        }
    }

    private static void AssertEntry(XamlSourceMap actual, string childPath, XamlSourceMap expected, string expectedType)
    {
        Assert.True(actual.TryGet(childPath, out var a), $"generated map missing path '{childPath}'");
        Assert.True(expected.TryGet(childPath, out var e), $"parser map missing path '{childPath}'");
        Assert.Equal(expectedType, a.TypeName);
        Assert.Equal(e.Line, a.Line);
        Assert.Equal(e.Column, a.Column);
        Assert.Equal(e.TypeName, a.TypeName);
        Assert.Equal(e.ChildCount, a.ChildCount);
    }

    // ---- harness ----

    private static (Compilation Output, ImmutableArray<Diagnostic> Diagnostics, string? Generated) Run(
        (string Name, string Xaml, bool Marked) file)
        => Run((file.Name, file.Xaml, file.Marked, @"C:\proj\" + file.Name), source: null);

    private static (Compilation Output, ImmutableArray<Diagnostic> Diagnostics, string? Generated) Run(
        (string Name, string Xaml, bool Marked) file,
        string source)
        => Run((file.Name, file.Xaml, file.Marked, @"C:\proj\" + file.Name), source);

    private static (Compilation Output, ImmutableArray<Diagnostic> Diagnostics, string? Generated) Run(
        (string Name, string Xaml, bool Marked, string Path) file,
        string? source = null,
        MetadataReference? additionalReference = null,
        string? relativePath = null,
        string? projectDirectory = null)
    {
        var parseOptions = new CSharpParseOptions(LanguageVersion.Latest);
        var compilation = CSharpCompilation.Create(
            assemblyName: "GenTest_" + System.Guid.NewGuid().ToString("N"),
            syntaxTrees: source is null
                ? System.Array.Empty<SyntaxTree>()
                : ImmutableArray.Create<SyntaxTree>(
                    CSharpSyntaxTree.ParseText(source, parseOptions)),
            references: additionalReference is null
                ? References
                : References.Add(additionalReference),
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        var additionalText = new TestAdditionalText(file.Path, file.Xaml);
        var optionsProvider = new TestOptionsProvider(additionalText, file.Marked, relativePath, projectDirectory);

        var driver = CSharpGeneratorDriver.Create(
            generators: new[] { new XamlSourceMapGenerator().AsSourceGenerator() },
            additionalTexts: ImmutableArray.Create<AdditionalText>(additionalText),
            parseOptions: parseOptions,
            optionsProvider: optionsProvider);

        var result = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);
        var runResult = result.GetRunResult();
        var generated = runResult.GeneratedTrees.Length == 0
            ? null
            : runResult.GeneratedTrees[0].ToString();

        return (output, diagnostics, generated);
    }

    private static MetadataReference CreateNamespacePrefixReference()
        => CreateNamespacePrefixReference(
            "XmlnsPrefixReference_" + System.Guid.NewGuid().ToString("N"),
            ProjectNamespacePrefixSource);

    private static MetadataReference CreateNamespacePrefixReference(
        string assemblyName,
        string source,
        params MetadataReference[] additionalReferences)
    {
        var parseOptions = new CSharpParseOptions(LanguageVersion.Latest);
        var compilation = CSharpCompilation.Create(
            assemblyName,
            syntaxTrees: ImmutableArray.Create<SyntaxTree>(
                CSharpSyntaxTree.ParseText(source, parseOptions)),
            references: References.AddRange(additionalReferences),
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var ms = new System.IO.MemoryStream();
        var emit = compilation.Emit(ms);
        Assert.True(
            emit.Success,
            string.Join("\n", emit.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        return MetadataReference.CreateFromImage(ms.ToArray());
    }

    private static void LoadAndRunModuleInitializer(Compilation output)
    {
        using var ms = new System.IO.MemoryStream();
        var emit = output.Emit(ms);
        Assert.True(emit.Success, string.Join("\n", emit.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        ms.Position = 0;
        var assembly = Assembly.Load(ms.ToArray());
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
    }

    private static readonly ImmutableArray<MetadataReference> References = BuildReferences();

    private static ImmutableArray<MetadataReference> BuildReferences()
    {
        var trusted = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? string.Empty)
            .Split(System.IO.Path.PathSeparator, System.StringSplitOptions.RemoveEmptyEntries);
        var refs = trusted.Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)).ToList();

        void AddIfMissing(System.Type t)
        {
            var loc = t.Assembly.Location;
            if (!string.IsNullOrEmpty(loc) && !refs.Any(r => r is PortableExecutableReference pe &&
                string.Equals(pe.FilePath, loc, System.StringComparison.OrdinalIgnoreCase)))
                refs.Add(MetadataReference.CreateFromFile(loc));
        }

        AddIfMissing(typeof(object));
        AddIfMissing(typeof(XamlSourceMap)); // Agent.Core — so generated provider compiles.
        AddIfMissing(typeof(Microsoft.Maui.Controls.XmlnsPrefixAttribute));
        AddIfMissing(typeof(Microsoft.Maui.Controls.XmlnsDefinitionAttribute));
        return refs.ToImmutableArray();
    }

    private sealed class TestAdditionalText : AdditionalText
    {
        private readonly SourceText _text;
        public TestAdditionalText(string path, string content)
        {
            Path = path;
            _text = SourceText.From(content);
        }
        public override string Path { get; }
        public override SourceText GetText(System.Threading.CancellationToken cancellationToken = default) => _text;
    }

    private sealed class TestOptionsProvider : AnalyzerConfigOptionsProvider
    {
        private readonly AdditionalText _file;
        private readonly bool _marked;
        private readonly string? _relativePath;
        private readonly string? _projectDirectory;
        public TestOptionsProvider(AdditionalText file, bool marked, string? relativePath = null, string? projectDirectory = null)
        {
            _file = file;
            _marked = marked;
            _relativePath = relativePath;
            _projectDirectory = projectDirectory;
        }
        public override AnalyzerConfigOptions GlobalOptions => _projectDirectory is null
            ? EmptyOptions.Instance
            : new TestOptions("build_property.MSBuildProjectDirectory", _projectDirectory);
        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => EmptyOptions.Instance;
        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile)
            => ReferenceEquals(textFile, _file) && _marked ? new MarkedOptions(_relativePath) : EmptyOptions.Instance;
    }

    private sealed class MarkedOptions(string? relativePath) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, out string value)
        {
            if (key == "build_metadata.AdditionalFiles.DevFlowXaml") { value = "true"; return true; }
            if (key == "build_metadata.AdditionalFiles.RelativePath" && relativePath is not null)
            {
                value = relativePath;
                return true;
            }
            value = null!;
            return false;
        }
    }

    private sealed class TestOptions(string name, string optionValue) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, out string value)
        {
            value = optionValue;
            return key == name;
        }
    }

    private sealed class EmptyOptions : AnalyzerConfigOptions
    {
        public static readonly EmptyOptions Instance = new();
        public override bool TryGetValue(string key, out string value) { value = null!; return false; }
    }
}
