using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;
using MauiPath = Microsoft.Maui.Controls.Shapes.Path;

namespace UwpSample.Pages;

public class ShapesDemoPage : ContentPage
{
    public ShapesDemoPage()
    {
        Title = "Shapes";
        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = 32,
                Spacing = 20,
                Children =
                {
                    new Label { Text = "Native UWP XAML shapes", FontSize = 26 },
                    new Rectangle
                    {
                        WidthRequest = 220,
                        HeightRequest = 90,
                        Fill = Colors.CornflowerBlue,
                        Stroke = Colors.Navy,
                        StrokeThickness = 4,
                        StrokeDashArray = new DoubleCollection { 8, 3 },
                    },
                    new Ellipse
                    {
                        WidthRequest = 160,
                        HeightRequest = 110,
                        Fill = Colors.LightGreen,
                        Stroke = Colors.DarkGreen,
                        StrokeThickness = 3,
                    },
                    new RoundRectangle
                    {
                        WidthRequest = 220,
                        HeightRequest = 90,
                        CornerRadius = 22,
                        Fill = Colors.LightPink,
                        Stroke = Colors.DarkRed,
                        StrokeThickness = 3,
                    },
                    new Line
                    {
                        WidthRequest = 220,
                        HeightRequest = 70,
                        X1 = 0,
                        Y1 = 65,
                        X2 = 210,
                        Y2 = 5,
                        Stroke = Colors.DarkOrange,
                        StrokeThickness = 5,
                        StrokeLineCap = PenLineCap.Round,
                    },
                    new Polygon
                    {
                        WidthRequest = 180,
                        HeightRequest = 120,
                        Points = new PointCollection
                        {
                            new(90, 0),
                            new(180, 110),
                            new(0, 110),
                        },
                        Fill = Colors.Gold,
                        Stroke = Colors.DarkGoldenrod,
                        StrokeThickness = 3,
                    },
                    new Polyline
                    {
                        WidthRequest = 220,
                        HeightRequest = 90,
                        Points = new PointCollection
                        {
                            new(0, 80),
                            new(55, 10),
                            new(110, 80),
                            new(165, 10),
                            new(220, 80),
                        },
                        Stroke = Colors.Purple,
                        StrokeThickness = 4,
                        StrokeLineJoin = PenLineJoin.Round,
                    },
                    new MauiPath
                    {
                        WidthRequest = 220,
                        HeightRequest = 100,
                        Data = new PathGeometry
                        {
                            Figures =
                            {
                                new PathFigure
                                {
                                    StartPoint = new Point(0, 80),
                                    Segments =
                                    {
                                        new BezierSegment
                                        {
                                            Point1 = new Point(55, 0),
                                            Point2 = new Point(165, 100),
                                            Point3 = new Point(220, 20),
                                        },
                                    },
                                },
                                new PathFigure
                                {
                                    StartPoint = new Point(0, 50),
                                    Segments =
                                    {
                                        new ArcSegment
                                        {
                                            Point = new Point(220, 50),
                                            Size = new Size(110, 50),
                                            SweepDirection = SweepDirection.Clockwise,
                                        },
                                    },
                                },
                            },
                        },
                        Stroke = Colors.Crimson,
                        StrokeThickness = 4,
                    },
                },
            },
        };
    }
}
