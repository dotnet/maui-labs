using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Platforms.MacOS.Platform;

namespace Microsoft.Maui.Platforms.MacOS.Tests;

public class BorderGeometryTests
{
    static void AssertBounds(RectF expected, RectF actual)
    {
        Assert.Equal(expected.X, actual.X, 0.01);
        Assert.Equal(expected.Y, actual.Y, 0.01);
        Assert.Equal(expected.Width, actual.Width, 0.01);
        Assert.Equal(expected.Height, actual.Height, 0.01);
    }

    static RectF ClipBounds(IShape shape, Rect bounds, double thickness) =>
        MacOSBorderGeometry.GetContentClip(shape, bounds, thickness)!.GetBoundsByFlattening(1);

    [Theory]
    [InlineData(500, -1, double.PositiveInfinity, 500)]
    [InlineData(500, 200, double.PositiveInfinity, 200)]
    [InlineData(500, -1, 300, 300)]
    [InlineData(500, 400, 300, 300)]
    [InlineData(100, 400, 300, 100)]
    [InlineData(double.PositiveInfinity, -1, double.PositiveInfinity, double.PositiveInfinity)]
    [InlineData(double.PositiveInfinity, double.NaN, 250, 250)]
    public void NarrowConstraint_UsesTheSmallestOfConstraintRequestAndMaximum(double constraint, double request, double maximum, double expected) =>
        Assert.Equal(expected, MacOSBorderGeometry.NarrowConstraint(constraint, request, maximum));

    [Fact]
    public void GetDashLengths_SolidLineHasNoPattern()
    {
        Assert.Null(MacOSBorderGeometry.GetDashLengths(null, 2));
        Assert.Null(MacOSBorderGeometry.GetDashLengths([], 2));
    }

    [Fact]
    public void GetDashLengths_ScalesByThickness()
    {
        Assert.Equal([6, 3], MacOSBorderGeometry.GetDashLengths([2, 1], 3)!);
    }

    [Fact]
    public void GetDashLengths_RepeatsAnOddPatternOnce()
    {
        Assert.Equal([4, 2, 6, 4, 2, 6], MacOSBorderGeometry.GetDashLengths([2, 1, 3], 2)!);
    }

    [Fact]
    public void GetContentClip_RectangleIsInsetByTheBordersStrokeAndHalfTheShapes()
    {
        // iOS (ContentView.UpdateClip): the shape is computed for the bounds less the Border's thickness on each side,
        // then moved inside the stroke; the shape's own StrokeThickness (1 by default) insets it by another half.
        var clip = ClipBounds(new Rectangle(), new Rect(0, 0, 100, 50), thickness: 10);

        AssertBounds(new RectF(10.5f, 10.5f, 79, 29), clip);
    }

    [Fact]
    public void GetContentClip_RoundRectangleCombinesBorderAndShapeThickness()
    {
        // Border only copies its StrokeThickness to the shape when it is 0, so a 10-point Border on a default
        // RoundRectangle (StrokeThickness 1, Aspect Fill) clips 10.5 points in, the same as on iOS.
        var clip = ClipBounds(new RoundRectangle(), new Rect(0, 0, 100, 50), thickness: 10);

        AssertBounds(new RectF(10.5f, 10.5f, 79, 29), clip);
    }

    [Fact]
    public void GetContentClip_RoundRectangleWithoutShapeStrokeStartsAtTheBordersInnerEdge()
    {
        var clip = ClipBounds(new RoundRectangle { CornerRadius = 20, StrokeThickness = 0 }, new Rect(0, 0, 100, 50), thickness: 4);

        AssertBounds(new RectF(4, 4, 92, 42), clip);
    }

    [Fact]
    public void GetContentClip_WithoutAStrokeFillsTheBounds()
    {
        var clip = ClipBounds(new RoundRectangle { CornerRadius = 20, StrokeThickness = 0 }, new Rect(0, 0, 100, 50), thickness: 0);

        AssertBounds(new RectF(0, 0, 100, 50), clip);
    }

    [Fact]
    public void GetContentClip_EllipseKeepsTheBoundsOrigin()
    {
        var clip = ClipBounds(new Ellipse { StrokeThickness = 0 }, new Rect(20, 30, 100, 50), thickness: 5);

        AssertBounds(new RectF(25, 35, 90, 40), clip);
    }

    [Fact]
    public void GetContentClip_IsEmptyWhenTheStrokeIsWiderThanTheBounds()
    {
        var clip = ClipBounds(new Rectangle { StrokeThickness = 0 }, new Rect(0, 0, 10, 10), thickness: 8);

        Assert.Equal(0, clip.Width, 0.01);
        Assert.Equal(0, clip.Height, 0.01);
    }
}
