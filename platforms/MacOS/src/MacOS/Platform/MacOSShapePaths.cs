using System.Numerics;
using Microsoft.Maui.Graphics;
using Stretch = Microsoft.Maui.Controls.Stretch;

namespace Microsoft.Maui.Platforms.MacOS.Platform;

/// <summary>Computes shape paths the way .NET MAUI's platform builds do.</summary>
internal static class MacOSShapePaths
{
    /// <summary>
    /// The shape's path for the given bounds, stretched and positioned as its <c>Aspect</c> asks.
    /// </summary>
    public static PathF? PathForBounds(IShape shape, Rect bounds)
    {
        var path = shape.PathForBounds(bounds);
        if (path is not null && GetAspectTransform(shape, path, bounds) is { } transform)
            path.Transform(transform);

        return path;
    }

    /// <summary>
    /// The transform that fits a path computed for <paramref name="viewBounds"/> into them as the shape's
    /// <c>Aspect</c> asks, or <see langword="null"/> when none is needed.
    /// </summary>
    /// <remarks>
    /// Ported from <c>Shape.TransformPathForBounds</c> in dotnet/maui
    /// (src/Controls/src/Core/Shapes/Shape.cs, MIT license). MAUI only compiles that body into its platform
    /// builds (<c>#if PLATFORM</c>), and the AppKit backend runs on MAUI's platform-neutral build, so without this
    /// a Path keeps its own coordinates, an Ellipse ignores the rectangle's origin, and no shape is inset by half
    /// its stroke. Applying it to a path that already fits its bounds changes nothing.
    /// </remarks>
    public static Matrix3x2? GetAspectTransform(IShape shape, PathF path, Rect viewBounds)
    {
        if (shape is not Microsoft.Maui.Controls.Shapes.Shape mauiShape)
            return null;

        // Like MAUI: GetBoundsByFlattening(0.001), the default, returns incorrect results for curves.
        var pathBounds = path.GetBoundsByFlattening(1);

        var strokeThickness = mauiShape.StrokeThickness;
        viewBounds.X += strokeThickness / 2;
        viewBounds.Y += strokeThickness / 2;
        viewBounds.Width -= strokeThickness;
        viewBounds.Height -= strokeThickness;

        Matrix3x2 transform;
        if (mauiShape.Aspect == Stretch.None)
        {
            float translateX = 0;
            float translateY = 0;

            if (viewBounds.Left > pathBounds.Left)
                translateX = (float)(viewBounds.Left - pathBounds.Left);
            else if (pathBounds.Right > viewBounds.Right)
                translateX = (float)(viewBounds.Right - pathBounds.Right);

            if (viewBounds.Top > pathBounds.Top)
                translateY = (float)(viewBounds.Top - pathBounds.Top);
            else if (pathBounds.Bottom > viewBounds.Bottom)
                translateY = (float)(viewBounds.Bottom - pathBounds.Bottom);

            transform = translateX != 0 || translateY != 0
                ? Matrix3x2.CreateTranslation(translateX, translateY)
                : Matrix3x2.Identity;
        }
        else
        {
            transform = Matrix3x2.Identity;

            var calculatedWidth = (float)(viewBounds.Width / pathBounds.Width);
            var calculatedHeight = (float)(viewBounds.Height / pathBounds.Height);
            var widthScale = float.IsNaN(calculatedWidth) || float.IsInfinity(calculatedWidth) ? 0 : calculatedWidth;
            var heightScale = float.IsNaN(calculatedHeight) || float.IsInfinity(calculatedHeight) ? 0 : calculatedHeight;

            switch (mauiShape.Aspect)
            {
                case Stretch.Fill:
                    transform *= Matrix3x2.CreateScale(widthScale, heightScale);
                    transform *= Matrix3x2.CreateTranslation(
                        (float)(viewBounds.Left - widthScale * pathBounds.Left),
                        (float)(viewBounds.Top - heightScale * pathBounds.Top));
                    break;

                case Stretch.Uniform:
                    var minScale = Math.Min(widthScale, heightScale);
                    transform *= Matrix3x2.CreateScale(minScale, minScale);
                    transform *= Matrix3x2.CreateTranslation(
                        (float)(viewBounds.Left - minScale * pathBounds.Left + (viewBounds.Width - minScale * pathBounds.Width) / 2),
                        (float)(viewBounds.Top - minScale * pathBounds.Top + (viewBounds.Height - minScale * pathBounds.Height) / 2));
                    break;

                case Stretch.UniformToFill:
                    var maxScale = Math.Max(widthScale, heightScale);
                    transform *= Matrix3x2.CreateScale(maxScale, maxScale);
                    transform *= Matrix3x2.CreateTranslation(
                        (float)(viewBounds.Left - maxScale * pathBounds.Left),
                        (float)(viewBounds.Top - maxScale * pathBounds.Top));
                    break;
            }
        }

        return transform.IsIdentity ? null : transform;
    }
}
