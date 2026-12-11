using System.Numerics;
using Microsoft.Maui.Graphics;

namespace Microsoft.Maui.Platforms.MacOS.Platform;

/// <summary>The platform-neutral geometry of a Border or Frame: its measure, content clip and dash pattern.</summary>
internal static class MacOSBorderGeometry
{
    /// <summary>Narrows a measure constraint to the view's explicit size and maximum size.</summary>
    public static double NarrowConstraint(double constraint, double request, double maximum)
    {
        if (request >= 0 && double.IsFinite(request))
            constraint = Math.Min(constraint, request);
        return maximum >= 0 && double.IsFinite(maximum) ? Math.Min(constraint, maximum) : constraint;
    }

    /// <summary>
    /// The path a border's content is clipped to, in the border's coordinates, as .NET MAUI's iOS ContentView computes
    /// it: the shape for the bounds less the border's stroke thickness on every side (a RoundRectangle's corners shrunk
    /// by it too, like the internal <c>RoundRectangle.InnerPathForBounds</c>), moved inside the stroke.
    /// </summary>
    /// <remarks>
    /// Like iOS, the shape's own StrokeThickness also insets the path (by half of it), and Border only copies its
    /// StrokeThickness to the shape when it is 0, so the clip combines both thicknesses.
    /// </remarks>
    public static PathF? GetContentClip(IShape shape, Rect bounds, double thickness)
    {
        var clipBounds = new Rect(0, 0, Math.Max(0, bounds.Width - 2 * thickness), Math.Max(0, bounds.Height - 2 * thickness));

        PathF? path;
        if (shape is Microsoft.Maui.Controls.Shapes.RoundRectangle roundRectangle)
        {
            var t = (float)thickness;
            var radius = roundRectangle.CornerRadius;
            path = new PathF();
            path.AppendRoundedRectangle(t / 2, t / 2,
                Math.Max(0, (float)clipBounds.Width - t), Math.Max(0, (float)clipBounds.Height - t),
                (float)Math.Max(0, radius.TopLeft - t), (float)Math.Max(0, radius.TopRight - t),
                (float)Math.Max(0, radius.BottomLeft - t), (float)Math.Max(0, radius.BottomRight - t));
            var transform = MacOSShapePaths.GetAspectTransform(shape, path, clipBounds, includeStroke: true);
            if (transform is not null)
                path.Transform(transform.Value);
        }
        else
        {
            path = MacOSShapePaths.PathForBounds(shape, clipBounds, includeStroke: true);
        }

        path?.Transform(Matrix3x2.CreateTranslation((float)(bounds.X + thickness), (float)(bounds.Y + thickness)));
        return path;
    }

    /// <summary>
    /// Dash and gap lengths for a stroke: multiples of its thickness, with an odd pattern repeated once, as on iOS.
    /// <see langword="null"/> for a solid line.
    /// </summary>
    public static double[]? GetDashLengths(float[]? pattern, double thickness)
    {
        if (pattern is not { Length: > 0 })
            return null;

        var count = pattern.Length % 2 == 0 ? pattern.Length : 2 * pattern.Length;
        var lengths = new double[count];
        for (var i = 0; i < count; i++)
            lengths[i] = pattern[i % pattern.Length] * thickness;

        return lengths;
    }
}
