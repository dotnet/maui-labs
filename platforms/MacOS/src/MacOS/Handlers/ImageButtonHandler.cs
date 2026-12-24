using Microsoft.Maui.Handlers;
using AppKit;

using Microsoft.Maui.Platforms.MacOS.Platform;

namespace Microsoft.Maui.Platforms.MacOS.Handlers;

public partial class ImageButtonHandler : MacOSViewHandler<IImageButton, NSButton>
{
    public static readonly IPropertyMapper<IImageButton, ImageButtonHandler> Mapper =
        new PropertyMapper<IImageButton, ImageButtonHandler>(ViewMapper)
        {
            [nameof(IImage.Source)] = MapSource,
            [nameof(IImageButton.Padding)] = MapPadding,
            [nameof(IView.Background)] = MapBackground,
            [nameof(IButtonStroke.CornerRadius)] = MapCornerRadius,
            [nameof(IButtonStroke.StrokeColor)] = MapStrokeColor,
            [nameof(IButtonStroke.StrokeThickness)] = MapStrokeThickness,
        };

    public ImageButtonHandler() : base(Mapper)
    {
    }

    protected override NSButton CreatePlatformView()
    {
        return new MauiNSButton
        {
            BezelStyle = NSBezelStyle.Rounded,
            Title = string.Empty,
            ImagePosition = NSCellImagePosition.ImageOnly,
            Bordered = false,
            ImageScaling = NSImageScale.ProportionallyDown,
            UsesDefaultPadding = false,
        };
    }

    protected override void ConnectHandler(NSButton platformView)
    {
        base.ConnectHandler(platformView);
        platformView.Activated += OnActivated;
    }

    protected override void DisconnectHandler(NSButton platformView)
    {
        platformView.Activated -= OnActivated;
        base.DisconnectHandler(platformView);
    }

    void OnActivated(object? sender, EventArgs e)
    {
        VirtualView?.Clicked();
    }

    public static void MapSource(ImageButtonHandler handler, IImageButton imageButton)
    {
        if (imageButton.Source is IFileImageSource fileSource)
        {
            handler.PlatformView.Image = ImageHandler.FindBundleImage(fileSource.File);
        }
        else if (imageButton.Source is IUriImageSource uriSource)
        {
            _ = LoadImageFromUri(handler, uriSource.Uri);
        }
        else if (imageButton.Source is IFontImageSource fontSource)
        {
            handler.PlatformView.Image = FontImageSourceHelper.CreateImage(fontSource, handler.MauiContext);
        }
        else
            handler.PlatformView.Image = null;
        handler.PlatformView.InvalidateIntrinsicContentSize();
    }

    static async Task LoadImageFromUri(ImageButtonHandler handler, Uri uri)
    {
        try
        {
            using var client = new System.Net.Http.HttpClient();
            var data = await client.GetByteArrayAsync(uri);
            var nsImage = new NSImage(Foundation.NSData.FromArray(data));
            handler.PlatformView.Image = nsImage;
            handler.PlatformView.InvalidateIntrinsicContentSize();
        }
        catch
        {
            // Image load failed — leave button without image
        }
    }

    public static void MapPadding(ImageButtonHandler handler, IImageButton imageButton)
    {
        if (handler.PlatformView is MauiNSButton button)
            button.MauiPadding = imageButton.Padding;
    }

    public static void MapBackground(ImageButtonHandler handler, IImageButton imageButton)
    {
        var button = handler.PlatformView;
        button.Bordered = false;
        button.WantsLayer = true;
        if (button is MauiNSButton mauiButton)
        {
            mauiButton._linearGradient = imageButton.Background as Graphics.LinearGradientPaint;
            mauiButton._radialGradient = imageButton.Background as Graphics.RadialGradientPaint;
        }
        if (imageButton.Background is Graphics.SolidPaint solidPaint && solidPaint.Color != null)
        {
            handler.PlatformView.WantsLayer = true;
            handler.PlatformView.Bordered = false;
            handler.PlatformView.Layer!.BackgroundColor = solidPaint.Color.ToPlatformColor().CGColor;
        }
        else
        {
            if (handler.PlatformView.Layer is { } layer)
                layer.BackgroundColor = null;
        }
        button.NeedsDisplay = true;
    }

    public static void MapCornerRadius(ImageButtonHandler handler, IImageButton imageButton)
    {
        if (imageButton is IButtonStroke stroke)
        {
            var radius = Math.Max(0, stroke.CornerRadius);
            handler.PlatformView.WantsLayer = true;
            handler.PlatformView.Layer!.CornerRadius = (nfloat)radius;
            MacOSViewShadow.SetBoundsClip(handler.PlatformView, radius > 0);
            if (handler.PlatformView is MauiNSButton button)
                button._cornerRadius = radius;
        }
    }

    public static void MapStrokeColor(ImageButtonHandler handler, IImageButton imageButton)
    {
        if (imageButton is IButtonStroke stroke)
        {
            handler.PlatformView.WantsLayer = true;
            handler.PlatformView.Layer!.BorderColor = stroke.StrokeColor?.ToPlatformColor().CGColor;
        }
    }

    public static void MapStrokeThickness(ImageButtonHandler handler, IImageButton imageButton)
    {
        if (imageButton is IButtonStroke stroke && stroke.StrokeThickness >= 0)
        {
            handler.PlatformView.WantsLayer = true;
            handler.PlatformView.Layer!.BorderWidth = (nfloat)stroke.StrokeThickness;
        }
    }
}
