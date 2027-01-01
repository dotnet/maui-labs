using Microsoft.Maui.Graphics;
using Microsoft.Maui.Handlers;
using Windows.UI.Xaml;
using WRect = global::Windows.Foundation.Rect;
using WSize = global::Windows.Foundation.Size;

namespace Microsoft.Maui.Platforms.Windows.UWP.Handlers;

/// <summary>Base handler. MAUI's platform-neutral handlers neither measure nor arrange native views.</summary>
public abstract class UWPViewHandler<TVirtualView, TPlatformView> : ViewHandler<TVirtualView, TPlatformView>, ITapHost
    where TVirtualView : class, IView
    where TPlatformView : FrameworkElement
{
    TapListener? _taps;
    IView? _tapView;

    protected UWPViewHandler(IPropertyMapper mapper, CommandMapper? commandMapper = null)
        : base(mapper, commandMapper ?? UWPViewMappers.Commands)
    {
    }

    TapListener? ITapHost.Taps => _taps;

    internal TapListener? Taps => _taps;

    public override void SetVirtualView(IView view)
    {
        base.SetVirtualView(view);

        if (!ReferenceEquals(_tapView, view))
        {
            _taps?.Dispose();
            _tapView = view;
            _taps = view is Microsoft.Maui.Controls.View gestureView ? new TapListener(gestureView, PlatformView) : null;
        }
    }

    protected override void DisconnectHandler(TPlatformView platformView)
    {
        _taps?.Dispose();
        _taps = null;
        _tapView = null;
        base.DisconnectHandler(platformView);
    }

    public override Size GetDesiredSize(double widthConstraint, double heightConstraint)
    {
        // Unset MAUI dimensions are NaN, which XAML treats as automatic.
        PlatformView.Width = VirtualView.Width >= 0 ? VirtualView.Width : double.NaN;
        PlatformView.Height = VirtualView.Height >= 0 ? VirtualView.Height : double.NaN;

        PlatformView.Measure(new WSize(Math.Max(0, widthConstraint), Math.Max(0, heightConstraint)));

        return new Size(PlatformView.DesiredSize.Width, PlatformView.DesiredSize.Height);
    }

    public override void PlatformArrange(Rect rect)
    {
        if (rect.Width < 0 || rect.Height < 0)
            return;

        PlatformView.Arrange(new WRect(rect.X, rect.Y, rect.Width, rect.Height));
    }
}
