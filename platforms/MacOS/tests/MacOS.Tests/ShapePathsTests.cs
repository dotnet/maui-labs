using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Platforms.MacOS.Platform;
using MauiPath = Microsoft.Maui.Controls.Shapes.Path;

namespace Microsoft.Maui.Platforms.MacOS.Tests;

public class ShapePathsTests
{
    static RectF Bounds(IShape shape, Rect viewBounds) =>
        MacOSShapePaths.PathForBounds(shape, viewBounds)!.GetBoundsByFlattening(1);

    static void AssertBounds(RectF expected, RectF actual)
    {
        Assert.Equal(expected.X, actual.X, 0.01);
        Assert.Equal(expected.Y, actual.Y, 0.01);
        Assert.Equal(expected.Width, actual.Width, 0.01);
        Assert.Equal(expected.Height, actual.Height, 0.01);
    }

    static MauiPath Square(Stretch aspect) => new()
    {
        Aspect = aspect,
        StrokeThickness = 0,
        Data = (Geometry)new PathGeometryConverter().ConvertFromInvariantString("M0,0 L10,0 L10,10 L0,10 Z")!,
    };

    [Fact]
    public void PathForBounds_UniformPath_ScalesAndCentersInBounds()
    {
        var bounds = Bounds(Square(Stretch.Uniform), new Rect(0, 0, 120, 60));

        AssertBounds(new RectF(30, 0, 60, 60), bounds);
    }

    [Fact]
    public void PathForBounds_FillAndUniformToFillPaths_StretchToBounds()
    {
        AssertBounds(new RectF(0, 0, 120, 60), Bounds(Square(Stretch.Fill), new Rect(0, 0, 120, 60)));
        AssertBounds(new RectF(0, 0, 120, 120), Bounds(Square(Stretch.UniformToFill), new Rect(0, 0, 120, 60)));
    }

    [Fact]
    public void PathForBounds_EllipseHonorsTheBoundsOrigin()
    {
        var bounds = Bounds(new Ellipse { StrokeThickness = 0 }, new Rect(10, 20, 100, 50));

        AssertBounds(new RectF(10, 20, 100, 50), bounds);
    }

    [Fact]
    public void PathForBounds_BorderOutlineIsInsetByHalfTheShapesStroke()
    {
        var shape = new RoundRectangle { CornerRadius = 12, StrokeThickness = 4 };

        AssertBounds(new RectF(2, 2, 96, 46),
            MacOSShapePaths.PathForBounds(shape, new Rect(0, 0, 100, 50), includeStroke: true)!.GetBoundsByFlattening(1));
    }

    [Fact]
    public void PathForBounds_StandaloneShapeIsInsetForItsStrokeLikeMaui()
    {
        var stroked = new RoundRectangle { CornerRadius = 12, StrokeThickness = 4, Stroke = Colors.Black };
        var unstroked = new RoundRectangle { CornerRadius = 12, StrokeThickness = 4 };

        AssertBounds(new RectF(2, 2, 96, 46), Bounds(stroked, new Rect(0, 0, 100, 50)));
#if NET11_0_OR_GREATER
        // MAUI 11 only insets a standalone shape for a stroke it draws.
        AssertBounds(new RectF(0, 0, 100, 50), Bounds(unstroked, new Rect(0, 0, 100, 50)));
#else
        AssertBounds(new RectF(2, 2, 96, 46), Bounds(unstroked, new Rect(0, 0, 100, 50)));
#endif
    }

    [Fact]
    public void PathForBounds_PathWithoutAspectIsMovedInsideBounds()
    {
        var path = Square(Stretch.None);
        path.Data = (Geometry)new PathGeometryConverter().ConvertFromInvariantString("M-5,-5 L5,-5 L5,5 L-5,5 Z")!;

        AssertBounds(new RectF(0, 0, 10, 10), Bounds(path, new Rect(0, 0, 100, 50)));
    }
}
