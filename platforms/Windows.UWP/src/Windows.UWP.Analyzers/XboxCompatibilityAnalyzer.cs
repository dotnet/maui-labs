using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Microsoft.Maui.Platforms.Windows.UWP.Analyzers;

/// <summary>Warns when code uses MAUI APIs that may not work on Xbox.</summary>
[DiagnosticAnalyzer(Microsoft.CodeAnalysis.LanguageNames.CSharp)]
public sealed class XboxCompatibilityAnalyzer : DiagnosticAnalyzer
{
    // Adding a rule also requires its ID in buildTransitive targets and AnalyzerReleases.Unshipped.md.
    static readonly DiagnosticDescriptor DataTransfer = Rule("MAUIXBOX001", "Clipboard and sharing");
    static readonly DiagnosticDescriptor Pickers = Rule("MAUIXBOX002", "Media and file pickers");
    static readonly DiagnosticDescriptor Communication = Rule("MAUIXBOX003", "Communication and contacts");
    static readonly DiagnosticDescriptor Location = Rule("MAUIXBOX004", "Geolocation and geocoding");
    static readonly DiagnosticDescriptor Sensors = Rule("MAUIXBOX005", "Motion and environment sensors");
    static readonly DiagnosticDescriptor Feedback = Rule("MAUIXBOX006", "Vibration, haptics and flashlight");
    static readonly DiagnosticDescriptor AppActions = Rule("MAUIXBOX007", "App actions");
    static readonly DiagnosticDescriptor Windowing = Rule("MAUIXBOX008", "Window sizing and multiple windows");
    static readonly DiagnosticDescriptor Pointer = Rule("MAUIXBOX009", "Pointer and drag-and-drop gestures");
    static readonly DiagnosticDescriptor WebContent = Rule("MAUIXBOX010", "Web content focus and input");

    static readonly Dictionary<string, DiagnosticDescriptor> Types = BuildTypes();

    static readonly Dictionary<string, DiagnosticDescriptor> Members = new[]
    {
        "X", "Y", "Width", "Height", "MinimumWidth", "MinimumHeight", "MaximumWidth", "MaximumHeight",
    }
    .Select(name => "Microsoft.Maui.Controls.Window." + name)
    .Concat(new[] { "Microsoft.Maui.Controls.Application.OpenWindow", "Microsoft.Maui.Controls.Application.CloseWindow" })
    .ToDictionary(name => name, _ => Windowing);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(
        DataTransfer, Pickers, Communication, Location, Sensors, Feedback, AppActions, Windowing, Pointer, WebContent);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterOperationAction(Analyze,
            OperationKind.Invocation,
            OperationKind.PropertyReference,
            OperationKind.EventReference,
            OperationKind.MethodReference,
            OperationKind.ObjectCreation);
    }

    static void Analyze(OperationAnalysisContext context)
    {
        var operation = context.Operation;
        if (operation.Parent?.Kind == OperationKind.NameOf)
            return;

        var (symbol, rule) = Match(operation);
        if (rule is null)
            return;

        // `Clipboard.Default.SetTextAsync()` should warn once, not for both members.
        var instance = Instance(operation);
        while (instance is IConversionOperation conversion)
            instance = conversion.Operand;
        if (instance is not null && Match(instance).Rule == rule)
            return;

        context.ReportDiagnostic(Diagnostic.Create(rule, operation.Syntax.GetLocation(),
            symbol!.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat)));
    }

    static IOperation? Instance(IOperation operation) => operation switch
    {
        IInvocationOperation invocation => invocation.Instance,
        IMemberReferenceOperation member => member.Instance,
        _ => null,
    };

    static (ISymbol? Symbol, DiagnosticDescriptor? Rule) Match(IOperation operation)
    {
        ISymbol? symbol = operation switch
        {
            IInvocationOperation invocation => invocation.TargetMethod,
            IMemberReferenceOperation member => member.Member,
            IObjectCreationOperation creation => creation.Constructor,
            _ => null,
        };
        if (symbol?.ContainingType is not { } type)
            return default;

        var typeName = type.ToDisplayString();
        if (Types.TryGetValue(typeName, out var rule) || Members.TryGetValue(typeName + "." + symbol.Name, out rule))
            return (symbol, rule);

        return default;
    }

    static Dictionary<string, DiagnosticDescriptor> BuildTypes()
    {
        var types = new Dictionary<string, DiagnosticDescriptor>();

        // Essentials expose a static facade and an interface: `Clipboard` and `IClipboard`.
        void Essentials(DiagnosticDescriptor rule, string ns, params string[] names)
        {
            foreach (var name in names)
            {
                types[ns + "." + name] = rule;
                types[ns + ".I" + name] = rule;
            }
        }

        Essentials(DataTransfer, "Microsoft.Maui.ApplicationModel.DataTransfer", "Clipboard", "Share");
        Essentials(Pickers, "Microsoft.Maui.Media", "MediaPicker");
        Essentials(Pickers, "Microsoft.Maui.Storage", "FilePicker");
        Essentials(Communication, "Microsoft.Maui.ApplicationModel.Communication", "Email", "Sms", "PhoneDialer", "Contacts");
        Essentials(Location, "Microsoft.Maui.Devices.Sensors", "Geolocation", "Geocoding");
        Essentials(Sensors, "Microsoft.Maui.Devices.Sensors",
            "Accelerometer", "Barometer", "Compass", "Gyroscope", "Magnetometer", "OrientationSensor");
        Essentials(Feedback, "Microsoft.Maui.Devices", "Vibration", "HapticFeedback", "Flashlight");
        Essentials(AppActions, "Microsoft.Maui.ApplicationModel", "AppActions");

        foreach (var name in new[] { "PointerGestureRecognizer", "DragGestureRecognizer", "DropGestureRecognizer" })
            types["Microsoft.Maui.Controls." + name] = Pointer;

        types["Microsoft.Maui.Controls.WebView"] = WebContent;
        types["Microsoft.AspNetCore.Components.WebView.Maui.BlazorWebView"] = WebContent;
        types["Microsoft.Maui.Platforms.Windows.UWP.BlazorWebView.UWPBlazorWebView"] = WebContent;

        return types;
    }

    static DiagnosticDescriptor Rule(string id, string feature) => new(
        id,
        feature + " may not work on Xbox",
        "'{0}' may not work on Xbox (" + feature.ToLowerInvariant() + ")",
        "XboxCompatibility",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Guard the call for Xbox, suppress this diagnostic, or set <IgnoreXboxWarnings>true</IgnoreXboxWarnings>.",
        helpLinkUri: "https://github.com/dotnet/maui-labs/tree/main/platforms/Windows.UWP#xbox-warnings");
}
