using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls.Internals;
using Microsoft.Maui.Controls.Platform;
using MauiPage = Microsoft.Maui.Controls.Page;

namespace Microsoft.Maui.Platforms.Windows.UWP;

#if NET10_0
/// <summary>MAUI 10's dialog interface is internal, so it can only be implemented by a runtime proxy.</summary>
public class UWPAlertProxy : DispatchProxy
{
    const string InterfaceName = "Microsoft.Maui.Controls.Platform.AlertManager+IAlertManagerSubscription";

    internal const string Unsupported = "DisplayAlert, DisplayActionSheet and DisplayPromptAsync are not supported "
        + "on .NET 10 with Native AOT, and their tasks never complete. Target .NET 11 to use dialogs.";

    [DynamicDependency(DynamicallyAccessedMemberTypes.All,
        "Microsoft.Maui.Controls.Platform.AlertManager.IAlertManagerSubscription", "Microsoft.Maui.Controls")]
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "The interface is preserved by DynamicDependency.")]
    [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "The interface is preserved by DynamicDependency.")]
    internal static void Register(IServiceCollection services)
    {
        if (!RuntimeFeature.IsDynamicCodeSupported)
            return;

        var type = typeof(MauiPage).Assembly.GetType(InterfaceName)
            ?? throw new NotSupportedException($"{InterfaceName} was not found.");
        services.AddSingleton(type, Create(type, typeof(UWPAlertProxy)));
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (args is [MauiPage sender, var request])
        {
            switch (request)
            {
                case AlertArguments alert:
                    UWPDialogService.Alert(sender, alert);
                    break;
                case ActionSheetArguments sheet:
                    UWPDialogService.ActionSheet(sender, sheet);
                    break;
                case PromptArguments prompt:
                    UWPDialogService.Prompt(sender, prompt);
                    break;
            }
        }
        return null;
    }
}
#else
internal sealed class UWPAlertSubscription : IAlertManagerSubscription
{
    public void OnAlertRequested(MauiPage sender, AlertArguments arguments) => UWPDialogService.Alert(sender, arguments);

    public void OnActionSheetRequested(MauiPage sender, ActionSheetArguments arguments) =>
        UWPDialogService.ActionSheet(sender, arguments);

    public void OnPromptRequested(MauiPage sender, PromptArguments arguments) => UWPDialogService.Prompt(sender, arguments);

    public void OnPageBusy(MauiPage sender, bool enabled)
    {
    }
}
#endif
