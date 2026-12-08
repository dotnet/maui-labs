using Microsoft.Maui.Graphics;

namespace Microsoft.Maui.Platforms.MacOS.Handlers;

static class WebViewSizing
{
    const double UnconstrainedSize = 400;

    /// <summary>
    /// A web view has no content size of its own: it takes WidthRequest and HeightRequest when set, otherwise the space
    /// it is offered, or a default size when that is unconstrained. Minimum and maximum sizes still apply.
    /// </summary>
    public static Size Measure(IView view, double widthConstraint, double heightConstraint) => new(
        Resolve(view.Width, view.MinimumWidth, view.MaximumWidth, widthConstraint),
        Resolve(view.Height, view.MinimumHeight, view.MaximumHeight, heightConstraint));

    static double Resolve(double request, double minimum, double maximum, double constraint)
    {
        var size = IsRequested(request) ? request : double.IsFinite(constraint) ? constraint : UnconstrainedSize;
        if (IsRequested(minimum))
            size = Math.Max(size, minimum);
        return IsRequested(maximum) ? Math.Min(size, maximum) : size;
    }

    static bool IsRequested(double value) => value >= 0 && double.IsFinite(value);
}
