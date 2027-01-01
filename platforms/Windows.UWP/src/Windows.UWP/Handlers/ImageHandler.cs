using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;
using XImage = global::Windows.UI.Xaml.Controls.Image;

namespace Microsoft.Maui.Platforms.Windows.UWP.Handlers;

/// <summary>Shows file, URI and stream images, and font glyphs. SVG isn't supported.</summary>
public class ImageHandler : UWPViewHandler<IImage, Grid>
{
    public static readonly IPropertyMapper<IImage, ImageHandler> Mapper =
        new PropertyMapper<IImage, ImageHandler>(UWPViewMappers.Properties)
        {
            [nameof(IImage.Source)] = MapSource,
            [nameof(IImage.Aspect)] = MapAspect,
            [nameof(IImage.IsAnimationPlaying)] = MapIsAnimationPlaying,
        };

    readonly XImage _image = new();
    CancellationTokenSource? _loading;

    public ImageHandler() : base(Mapper)
    {
    }

    protected override Grid CreatePlatformView() => new();

    protected override void DisconnectHandler(Grid platformView)
    {
        Reset(platformView);
        base.DisconnectHandler(platformView);
    }

    void Reset(Grid grid)
    {
        _loading?.Cancel();
        _loading = null;
        _image.Source = null;
        grid.Children.Clear();
    }

    static void MapAspect(ImageHandler handler, IImage image) =>
        handler._image.Stretch = image.Aspect switch
        {
            Aspect.AspectFill => Stretch.UniformToFill,
            Aspect.Fill => Stretch.Fill,
            Aspect.Center => Stretch.None,
            _ => Stretch.Uniform,
        };

    static void MapIsAnimationPlaying(ImageHandler handler, IImage image)
    {
        if (handler._image.Source is not BitmapImage { IsAnimatedBitmap: true } bitmap)
            return;

        if (image.IsAnimationPlaying)
            bitmap.Play();
        else
            bitmap.Stop();
    }

    static void MapSource(ImageHandler handler, IImage image) => _ = handler.LoadAsync(image);

    // Continuations must stay on the UI thread, so don't use ConfigureAwait(false).
    async Task LoadAsync(IImage image)
    {
        Reset(PlatformView);
        Taps?.Update();
        var source = image.Source;
        if (source is null)
        {
            image.UpdateIsLoading(false);
            return;
        }

        var loading = _loading = new CancellationTokenSource();
        image.UpdateIsLoading(true);
        try
        {
            if (source is IFontImageSource font)
            {
                PlatformView.Children.Add(CreateGlyph(font));
                image.UpdateIsLoading(false);
                return;
            }

            var bitmap = new BitmapImage { AutoPlay = image.IsAnimationPlaying };
            bitmap.ImageOpened += (_, _) => Complete(image, loading, null);
            bitmap.ImageFailed += (_, e) => Complete(image, loading, new InvalidOperationException(e.ErrorMessage));
            _image.Source = bitmap;
            PlatformView.Children.Add(_image);

            switch (source)
            {
                case IFileImageSource file:
                    await SetFileAsync(bitmap, file.File, loading.Token);
                    break;
                case IUriImageSource uri:
                    if (!uri.CachingEnabled)
                        bitmap.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                    bitmap.UriSource = uri.Uri;
                    break;
                case IStreamImageSource stream:
                    using (var content = await stream.GetStreamAsync(loading.Token))
                        await SetStreamAsync(bitmap, content, loading.Token);
                    break;
                default:
                    throw new NotSupportedException($"Unsupported image source {source.GetType().Name}.");
            }
        }
        catch (Exception ex)
        {
            Complete(image, loading, ex);
        }
    }

    // Results for a source that has since been replaced are ignored.
    void Complete(IImage image, CancellationTokenSource loading, Exception? error)
    {
        if (!ReferenceEquals(loading, _loading))
            return;

        image.UpdateIsLoading(false);
        if (error is not null)
        {
            MauiContext?.Services.GetService<ILoggerFactory>()?.CreateLogger<ImageHandler>()
                .LogWarning(error, "Unable to load image.");
        }
    }

    static async Task SetFileAsync(BitmapImage bitmap, string file, CancellationToken token)
    {
        if (Path.IsPathRooted(file))
        {
            using var content = File.OpenRead(file);
            await SetStreamAsync(bitmap, content, token);
            return;
        }

        string[] candidates = [file, $"Assets/{file}", $"Resources/Images/{file}"];
        var match = candidates.FirstOrDefault(c => File.Exists(Path.Combine(AppContext.BaseDirectory, c)));
        // Without an exact file, ms-appx can still resolve scale-qualified assets.
        bitmap.UriSource = new Uri($"ms-appx:///{(match ?? file).Replace('\\', '/')}");
    }

    static async Task SetStreamAsync(BitmapImage bitmap, Stream content, CancellationToken token)
    {
        using var memory = new MemoryStream();
        await content.CopyToAsync(memory, token);
        token.ThrowIfCancellationRequested();
        memory.Position = 0;
        await bitmap.SetSourceAsync(memory.AsRandomAccessStream());
    }

    FontIcon CreateGlyph(IFontImageSource source)
    {
        var icon = new FontIcon { Glyph = source.Glyph ?? string.Empty };
        UWPViewMappers.SetBrush(icon, IconElement.ForegroundProperty, source.Color);
        UWPViewMappers.SetFontSize(icon, FontIcon.FontSizeProperty, source.Font.Size);
        UWPViewMappers.SetFont(this, icon, source.Font, FontIcon.FontFamilyProperty, FontIcon.FontWeightProperty, FontIcon.FontStyleProperty);
        return icon;
    }
}
