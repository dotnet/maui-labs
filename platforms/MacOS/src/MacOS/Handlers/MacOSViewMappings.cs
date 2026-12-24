using AppKit;
using Microsoft.Maui.Handlers;
using AppKitMappings = Microsoft.Maui.Platforms.MacOS.Handlers.MacOSViewHandler<Microsoft.Maui.IView, AppKit.NSView>;

namespace Microsoft.Maui.Platforms.MacOS.Handlers;

internal static class MacOSViewMappings
{
    static MacOSViewMappings()
    {
        var mapper = ViewHandler.ViewMapper;
        // Compose under existing app mappings, including customizations installed before hosting.
        // Prepending keeps the previous entry, so MAUI's own ViewHandler mapper still runs afterwards. The backend
        // uses MAUI's platform-neutral net10.0/net11.0 builds, where those mappers update nothing natively. MapClip
        // and MapShadow also re-evaluate HasContainer, whose setup is a no-op there and whose change only re-runs the
        // Visibility mapping. MAUI's ZIndex mapper is a command, not a key in this property mapper, so it is untouched.
        mapper.PrependToMapping(nameof(IView.Shadow), AppKitMappings.MapShadow);
        mapper.PrependToMapping(nameof(IView.Opacity), AppKitMappings.MapOpacity);
        mapper.PrependToMapping(nameof(IView.Visibility), AppKitMappings.MapVisibility);
        mapper.PrependToMapping(nameof(IView.IsEnabled), AppKitMappings.MapIsEnabled);
        mapper.PrependToMapping(nameof(IView.Background), AppKitMappings.MapBackground);
        mapper.PrependToMapping(nameof(IView.FlowDirection), AppKitMappings.MapFlowDirection);
        mapper.PrependToMapping(nameof(IView.AutomationId), AppKitMappings.MapAutomationId);
        mapper.PrependToMapping(nameof(IView.Clip), AppKitMappings.MapClip);
        mapper.PrependToMapping(nameof(IView.TranslationX), AppKitMappings.MapTranslation);
        mapper.PrependToMapping(nameof(IView.TranslationY), AppKitMappings.MapTranslation);
        mapper.PrependToMapping(nameof(IView.Rotation), AppKitMappings.MapTransform);
        mapper.PrependToMapping(nameof(IView.RotationX), AppKitMappings.MapTransform);
        mapper.PrependToMapping(nameof(IView.RotationY), AppKitMappings.MapTransform);
        mapper.PrependToMapping(nameof(IView.Scale), AppKitMappings.MapTransform);
        mapper.PrependToMapping(nameof(IView.ScaleX), AppKitMappings.MapTransform);
        mapper.PrependToMapping(nameof(IView.ScaleY), AppKitMappings.MapTransform);
        mapper.PrependToMapping(nameof(IView.AnchorX), AppKitMappings.MapTransform);
        mapper.PrependToMapping(nameof(IView.AnchorY), AppKitMappings.MapTransform);
        mapper.PrependToMapping(nameof(IView.InputTransparent), AppKitMappings.MapInputTransparent);
        mapper.PrependToMapping(nameof(IView.ZIndex), AppKitMappings.MapZIndex);
        mapper.PrependToMapping("ContextFlyout", AppKitMappings.MapContextFlyout);
        mapper.PrependToMapping("ToolTipProperties.Text", AppKitMappings.MapToolTip);
        mapper.PrependToMapping(nameof(IView.Semantics), AppKitMappings.MapSemantics);

        var commands = ViewHandler.ViewCommandMapper;
        commands.PrependToMapping(nameof(IView.Focus), AppKitMappings.MapFocus);
        commands.PrependToMapping(nameof(IView.Unfocus), AppKitMappings.MapUnfocus);
        commands.PrependToMapping(nameof(IView.InvalidateMeasure), (handler, view, args) =>
        {
            if (handler.PlatformView is NSView platformView)
                InvalidateNativeLayout(platformView);
        });
    }

    internal static void Initialize() { }

    internal static void InvalidateNativeLayout(NSView platformView)
    {
        platformView.InvalidateIntrinsicContentSize();
        for (var ancestor = platformView; ancestor != null; ancestor = ancestor.Superview)
        {
            if (ancestor is Platform.MacOSContainerView container)
                container.InvalidateCrossPlatformMeasure();
            ancestor.NeedsLayout = true;
        }
    }
}
