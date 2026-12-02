using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Maui.DevFlow.Agent.Core;
using Microsoft.Maui.DevFlow.Analyzers;

namespace Microsoft.Maui.DevFlow.Tests;

public class DevFlowActionRootsGeneratorTests
{
    [Fact]
    public void RootsEachInvocableActionByItsDocumentationIdTypeName()
    {
        var (output, generated) = Run("""
            using Microsoft.Maui.DevFlow.Agent.Core;
            public static class TopLevel
            {
                [DevFlowAction("seed")] public static void Seed() { }
            }
            namespace App.Tools
            {
                public static class Outer
                {
                    public static class Inner
                    {
                        [DevFlowAction("add")] public static int Add(int a, int b) => a + b;
                    }
                }
                public class Skipped
                {
                    [DevFlowAction("instance")] public void Instance() { }
                    [DevFlowAction("private")] private static void Private() { }
                    [DevFlowAction("generic")] public static void Generic<T>() { }
                }
                public static class Generic<T>
                {
                    [DevFlowAction("in-generic")] public static void InGeneric() { }
                }
            }
            """);

        Assert.NotNull(generated);
        Assert.Contains("[global::System.Runtime.CompilerServices.ModuleInitializer]", generated);
        Assert.Contains("DynamicDependency(\"Seed\", \"TopLevel\", \"ActionsTest\")", generated);
        Assert.Contains("DynamicDependency(\"Add\", \"App.Tools.Outer.Inner\", \"ActionsTest\")", generated);
        Assert.Equal(2, generated!.Split("DynamicDependency(").Length - 1);
        Assert.DoesNotContain(output.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public void GeneratesNothingWithoutActions()
    {
        var (_, generated) = Run("public static class Plain { public static void Run() { } }");

        Assert.Null(generated);
    }

    private static (Compilation Output, string? Generated) Run(string source)
    {
        var parseOptions = new CSharpParseOptions(LanguageVersion.Latest);
        var references = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .Append(MetadataReference.CreateFromFile(typeof(DevFlowActionAttribute).Assembly.Location));
        var compilation = CSharpCompilation.Create(
            "ActionsTest",
            [CSharpSyntaxTree.ParseText(source, parseOptions)],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var driver = CSharpGeneratorDriver.Create(
            generators: [new DevFlowActionRootsGenerator().AsSourceGenerator()],
            parseOptions: parseOptions);
        var result = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out _).GetRunResult();
        return (output, result.GeneratedTrees.Length == 0 ? null : result.GeneratedTrees[0].ToString());
    }
}
